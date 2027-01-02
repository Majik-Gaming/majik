using Majik.Core.CardText.Families;
using Majik.Core.CardText;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Cards;
using Majik.Core.Primitives;
using Majik.Core.Players;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>CR 109.5, 119.3 and 603.3a. The named players gain the evaluated amount.
    /// An omitted recipient is the controller. A group changes together: each player applies their own replacements
    /// before any total is written, and the changes are announced after all of them (CR 614.1, 616.1).</summary>
    public sealed record GainLife(QuantityDef Amount, Drawers? Who = null) : EffectDef
    {
        internal override bool WaitsForTurnDamage => true;

        internal override EffectDef? AtJoinedTarget(int slot) => Amount.ReadsTargetSlot ? null : AboutTargetPlayer(slot);

        internal override int? TargetPlayerSlot => Who is Drawers.Target target ? target.Slot : null;
        internal override QuantityDef LifeQuantity => Amount;
        internal override TriggerOffer LifeRecipientNeeds => NamedPlayerWords.Needs(Who);

        internal override EffectDef WithFixedLifeQuantity(int value) => this with { Amount = QuantityDef.Of(value) };

        internal override string? RevealedLifeWords() =>
            Who is null && Amount is QuantityDef.RevealedTopMaxManaValue ? "You gain life" : null;

        internal override EffectDef? AboutTargetPlayer(int slot) => Who is Drawers.Target ? this with { Who = new Drawers.Target(slot) } : null;

        internal override void ProjectSequenceWorth(ref Players.Agents.SequenceWorth worth) => worth.Add(this);

        internal override void ProjectDepartureWorth(ref DepartureWatchValue worth, in DepartureForecast departure)
        {
            if (Who is null or Drawers.You) worth.Benefit(departure.Watcher, Math.Min(2, departure.Amount(Amount) * 0.25));
        }

        internal override int AttackInstructionValue(in AttackInstructionWorth worth) =>
            Amount is QuantityDef.Fixed { Value: > 0 } gain && worth.Recipient(Who) is { } recipient
                ? LifeGainRiderPolicy.Worth(worth.Actor, recipient, gain.Value) : 0;

        internal override TriggerOffer EventAmountNeeds => Amount.EventAmountOffer;

        internal override int WatchedDamageLifeCost(Player player, Player controller, Player? namedController,
            Player? namedPlayer, int damage) => Amount is QuantityDef.TriggeringEventAmount && (Who switch
            {
                null or Drawers.You => player == controller,
                Drawers.ObjectController => player == namedController,
                Drawers.TriggeringPlayer => player == namedPlayer,
                _ => false,
            }) ? -damage : 0;

        internal override BotIntent Intent => BotIntent.Heal;

        internal override double ModeWorth(ModeJudge.View view) => Who is null or Drawers.You
            ? view.GainedLife : view.NamedGain(this);

        internal override double SurvivingSourceDamageReward(Player controller) => Who is null or Drawers.You
            && Amount is QuantityDef.Fixed gain ? Math.Max(0, controller.PreviewLifeGain(gain.Value)) / 2d : 0;

        internal override int WorthReturningPermanent(Player payer, Permanent source) =>
            Who is null or Drawers.You && Amount is QuantityDef.Fixed life && PaymentOfferPolicy.LowAfterLoss(payer, 0)
                ? Math.Max(0, payer.PreviewLifeGain(life.Value)) : 0;

        internal override bool HasInstructionValue => (Who is Drawers.Target or Drawers.Each) && Amount.CanReadForPlayer;

        internal override int? InstructionTargetValue(GameContext game, object candidate) =>
            Who is Drawers.Target && candidate is Player player && AmountForecast.For(Amount, game.Self) is { } value
                ? LifeGainRiderPolicy.Worth(game.Self, player, Math.Max(0, value)) : null;

        internal override int InstructionValue(GameContext game, ICard source, Func<Permanent, bool>? givesUp) =>
            Who is Drawers.Each group && AmountForecast.For(Amount, game.Self, source as Card, source as Permanent) is { } value
                ? LifeGainRiderPolicy.GroupWorth(game, game.Self, group, Math.Max(0, value)) : 0;

        internal override int? ResolutionSacrificeValue(EffectContext context, Permanent fodder) =>
            Forecast(context, context.Controller, Math.Max(0, Amount.ForecastOnPayment(fodder) ?? Amount.Evaluate(context)));

        internal override string? CastInstructionOnStack(IReadOnlyList<Targeting.TargetSpec> targets) =>
            Who is null && Amount is QuantityDef.Fixed ? OptionalQuestion(targets) : null;

        internal override string OptionalQuestion(IReadOnlyList<Targeting.TargetSpec> targets) =>
            Amount is QuantityDef.Fixed amount ? $"gain {DefinitionLiterals.Number(amount.Value)} life" : "gain life";

        // Asked before an optional price is paid. A counted amount can depend on that payment (CR 608.2c), and no standing
        // rule reads the amount to tell a gain from a loss, so 1 answers for it.
        internal override bool OnlyGainsInVain(Player self, EffectContext? resolving) => resolving is not null
            ? Forecast(resolving, self, Amount is QuantityDef.Fixed known ? known.Value : 1) <= 0
            : Who is null or Drawers.You && self.PreviewLifeGain(1) <= 0;

        private int Forecast(EffectContext context, Player self, int amount)
        {
            if (Who is null or Drawers.You)
                return ReferenceEquals(self, context.Controller) ? self.PreviewLifeGain(amount)
                    : LifeGainRiderPolicy.Worth(self, context.Controller, amount);
            return Who.Resolve(context).Sum(player => LifeGainRiderPolicy.Worth(self, player, amount));
        }

        internal override QuantityDef? PlayerAmount => Who is null or Drawers.You ? Amount : null;

        // CR 119.10: a counted gain of nothing is no gain.
        internal override Func<Game.SpellEmptinessProbe, bool>? WouldChangeSpell =>
            Amount.AsCounted is null && Amount is not QuantityDef.TargetPower ? null : Amount.AboveZero;

        internal override string? SourceIn(DefinitionSourceWriter writer)
        {
            if (Amount.SourceIn(writer) is not { } amount) return null;
            if (Who is null) return $"new EffectDef.GainLife({amount})";
            return Who.SourceIn(writer) is { } who ? $"new EffectDef.GainLife({amount}, {who})" : null;
        }

        // CR 119.7, 614.6: include the resulting gain or loss in the forecast.
        public override bool TakesLife() => true;

        public override int LifeChange(LibraryTakeProbe probe, Player player)
        {
            var named = Who switch
            {
                null or Drawers.You => ReferenceEquals(player, probe.Controller),
                Drawers.Each group => LifeGainRiderPolicy.Includes(group, probe.Controller, player),
                Drawers.Target => probe.Targeted.Contains(player),
                Drawers.TriggeringPlayer => ReferenceEquals(probe.TriggeringPlayer, player),
                Drawers.YouAnd { Others: Drawers.TriggeringPlayer } => ReferenceEquals(probe.Controller, player)
                    || ReferenceEquals(probe.TriggeringPlayer, player),
                _ => false,
            };
            return named ? player.PreviewLifeGain(LifeAmount(probe, Amount)) : 0;
        }

        internal override ValueTask Resolve(EffectContext context)
        {
            var amount = Amount.Evaluate(context);
            if (amount <= 0) return ValueTask.CompletedTask;
            if (Who is null or Drawers.You)
                Fx.GainLife(context.Controller, amount);
            else
                Fx.ChangeLifeTogether(context.Controller, Who.Resolve(context), amount);
            return ValueTask.CompletedTask;
        }
    }
}
