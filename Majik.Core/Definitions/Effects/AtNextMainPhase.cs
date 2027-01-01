using Majik.Core.Players;
using Majik.Core.Abilities;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Events;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Majik.Core.Primitives;
using Majik.Core.Services;
using Majik.Core.StateMachine;

using Majik.Core.Cards;
using Majik.Core.Players.Agents;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>"At the beginning of the next main phase this turn, [effect]": a delayed triggered ability
    /// (CR 603.7a) that is gone at cleanup if no main phase followed (CR 505.1, 514.2).</summary>
    public sealed record AtNextMainPhase(EffectDef Effect) : EffectDef
    {
        /// <summary>What the delayed ability does. Its firing carries no amount of the event that created it.</summary>
        public EffectDef Effect { get; } = Effect.EventAmountNeeds == TriggerOffer.None ? Effect
            : throw new ArgumentException("A delayed ability does not keep the amount of the event that created it.", nameof(Effect));

        internal override IEnumerable<LinkDef> Links => Effect.Links;

        internal override IEnumerable<EffectDef> InnerEffects => [Effect];

        public override int CardsTakenFromLibrary(LibraryTakeProbe probe, Player player) =>
            Effect.CardsTakenFromLibrary(probe, player);

        public override bool TakesLife() => Effect.TakesLife();

        public override int LifeChange(LibraryTakeProbe probe, Player player) =>
            Math.Min(0, Effect.LifeChange(probe, player));

        internal override ValueTask Resolve(EffectContext context)
        {
            var you = context.Controller;
            if ((ResolvingGame.Services(context.Resolution) ?? you.Game?.Services) is not { } services
                || context.Resolution.SourceCard is not { } card)
                return ValueTask.CompletedTask;
            var effect = Effect;
            var now = Game.LogicalClockScope.Current.NextTimestamp();
            services.Triggers.RegisterDelayed(new DelayedTriggeredAbility(card, you,
                new EventTriggerCondition<StepStartedEvent>((e, _) => e.StepType.IsMain() && e.Timestamp > now),
                About.NoObject,
                effects: [new Effect("at the beginning of the next main phase",
                    resolution => effect.Resolve(new EffectContext(resolution, card)))])
            {
                ExpiresAtCleanup = true,
            });
            return ValueTask.CompletedTask;
        }
    }

    /// <summary>"Draw a card for each ..." (CR 121.2): the number is counted as the instruction resolves
    /// (CR 608.2h). <paramref name="NamesYou"/> is the printed subject: "you draw a card".</summary>
    public sealed record Draw(QuantityDef Count, bool NamesYou = false) : EffectDef
    {
        internal override bool WaitsForTurnDamage => true;

        internal override Players.Agents.BotPolicies.AimPrice PriceOfAim(object aimed, bool itself, bool optional, int side) =>
            new(false, 0, side, 0);

        internal override int RepeatedAttackRewardValue => Count is QuantityDef.Fixed count ? 2 * count.Value : 1;

        internal override void ProjectSequenceWorth(ref Players.Agents.SequenceWorth worth) => worth.Add(this);

        internal override void ProjectDepartureWorth(ref DepartureWatchValue worth, in DepartureForecast departure) =>
            worth.Draw(departure.Watcher, departure.Amount(Count), departure.Optional);

        internal override int AttackInstructionValue(in AttackInstructionWorth worth) =>
            Count is QuantityDef.Fixed { Value: > 0 } count
                ? CombatHitValue.DrawWorth(worth.Actor, worth.Controller, count.Value, worth.Optional) : 0;

        internal override int WatchedDamageInstructionValue(in AttackInstructionWorth worth, int damage) =>
            Count is QuantityDef.TriggeringEventAmount
                ? CombatHitValue.DrawWorth(worth.Actor, worth.Controller, damage, worth.Optional) : AttackInstructionValue(worth);

        internal override Payments.PaymentPreference? PaymentWish => Count.PaymentWish;

        internal override int? CastPaymentValue(Game.GameContext game, Cards.ICard card, Game.SpellDefinition spell) =>
            Count is QuantityDef.Fixed draw
                ? draw.Value > game.Self.Zones.Library.Count ? 0 : draw.Value * Players.Agents.CreatureSacrificeActivationPolicy.PointsPerCard
                : null;

        internal override double ModeWorth(Players.Agents.ModeJudge.View view) => Count is QuantityDef.Fixed cards ? cards.Value : 1;

        internal override double OpenHitReward => Count is QuantityDef.Fixed cards
            ? cards.Value * (CreatureSacrificeActivationPolicy.PointsPerCard / 2d) : 0;

        internal override double SurvivingSourceDamageReward(Player controller) => Count is QuantityDef.Fixed count
            && controller.Zones.Library.Count > count.Value ? OpenHitReward : 0;

        internal override int? ResolutionSacrificeValue(EffectContext context, Permanent fodder)
        {
            var count = Count is QuantityDef.SacrificedPower ? fodder.GetEffectivePower() : Count.Evaluate(context);
            if (count <= 0 || !Fx.MayChooseToDraw(context.Controller, 1)) return 0;
            if (count > context.Controller.Zones.Library.Count
                && context.Controller.Replacements?.SavesFromEmptyLibrary(context.Controller) != true)
                return -SacrificeGain.Win;
            return CreatureSacrificeActivationPolicy.PointsPerCard * Math.Max(0, count);
        }

        internal override Func<Game.GameContext, object, bool>? WouldChangeSource => Count is QuantityDef.Scaled
            { Multiplier: var multiplier, Inner: QuantityDef.InView
                { Expression: Quantity.CountOf { Selector: ZoneSelector { Filter.ReadsEntryHistory: true } } count } }
                ? (game, source) => RecentEntryActivationPolicy.ShouldDraw(game, source, count, multiplier) : null;

        internal override QuantityDef? PlayerAmount => Count;

        internal override TriggerOffer EventAmountNeeds => Count.EventAmountOffer;

        internal override string? CastInstructionOnStack(IReadOnlyList<Targeting.TargetSpec> targets) =>
            OptionalQuestion(targets);

        internal override string? OptionalQuestion(IReadOnlyList<Targeting.TargetSpec> targets)
        {
            if (Count is not QuantityDef.Fixed count) return null;
            return count.Value == 1 ? "draw a card" : $"draw {count.Value} cards";
        }

        internal override string? SourceIn(DefinitionSourceWriter writer) =>
            Count.SourceIn(writer) is { } count
                ? $"new EffectDef.Draw({count}{(NamesYou ? ", NamesYou: true" : "")})" : null;

        internal override bool ReadsAnnouncedX => Count == QuantityDef.AnnouncedX;

        public override int CardsTakenFromLibrary(LibraryTakeProbe probe, Player player) =>
            ReferenceEquals(player, probe.Controller) ? Math.Max(0, Count.Evaluate(probe.Context())) : 0;

        public override bool DrawsAnnouncedX() => ReadsAnnouncedX;

        internal override async ValueTask Resolve(EffectContext context)
        {
            var count = Count.Evaluate(context);
            if (count > 0) await Fx.DrawCardsAsync(context.Controller, count, context.Resolution).ConfigureAwait(false);
        }
    }
}
