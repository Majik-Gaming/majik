using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Primitives;
using Majik.Core.Services;
using Majik.Core.ValueObjects;
using Majik.Core.CardText;

using Majik.Core.Players.Agents;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>CR 122.1. Put counters on the permanent or player selected by this instruction.</summary>
    public sealed record PutCounters(Affected Who, CounterType Counter, int Count, bool IsSupport = false) : EffectDef
    {
        public bool PlainSingular { get; init; }

        internal override Func<Game.SpellEmptinessProbe, bool>? WouldChangeSpell => Who is Affected.Each group
            ? probe => group.PicksAny(probe.Caster, probe.X ?? 0) : null;

        internal override Players.Agents.AttackChange SizeChangeAt(int slot) =>
            Counter == CounterType.PlusOnePlusOne && Who is Affected.Target target && target.Slot == slot ? new(Count, Count) : default;

        internal override Players.Agents.BotPolicies.AimPrice PriceOfAim(object aimed, bool itself, bool optional, int side) =>
            Counter == CounterType.MinusOneMinusOne && Names(Who, itself)
                ? new(Loses: aimed is Permanent shrunk && Players.Agents.SacrificeGain.ShrinksToDeath(shrunk, Count), 0, 0, 0)
                : new(false, 0, side, 0);

        internal override void ProjectDepartureWorth(ref DepartureWatchValue worth, in DepartureForecast departure)
        {
            if (Who is Affected.ThisObject && departure.WatcherSurvives) worth.Benefit(departure.Watcher, 1);
            if (departure.Frame.If is not null && Counter == CounterType.MinusOneMinusOne
                && Who is Affected.Target { Slot: var slot } && departure.Frame.Targets.Count > slot)
                worth.Benefit(departure.Watcher,
                    departure.Conditions.HarmfulTarget(departure, departure.Frame.Targets[slot], Count, this));
        }

        internal override EffectDef? AtJoinedTarget(int slot) =>
            Who is Affected.Target target ? this with { Who = target with { Slot = slot } } : null;

        // The damage forecast counts poison separately to account for lethal totals and prevention.
        internal override int WatchedDamageInstructionValue(in AttackInstructionWorth worth, int damage) =>
            Who is Affected.TriggeringPlayer && Counter == CounterType.Poison ? 0 : AttackInstructionValue(worth);

        internal override int AttackInstructionValue(in AttackInstructionWorth worth)
        {
            if (Who is Affected.TriggeringPlayer && Counter == CounterType.Poison && worth.NamedPlayer is { } player)
            {
                if (player.Replacements?.Prohibits(new PlayerCounterAddIntent(player, CounterType.Poison, Count)
                    { PutBy = worth.Controller, ByEffect = true }) == true) return 0;
                var value = player.PoisonCounters + Count >= Players.Player.LethalPoisonCounters ? SacrificeGain.Win : Count * 2;
                return CardData.ContextOpponents.AreOpposed(worth.Actor, player) ? value : -value;
            }
            if (Who is Affected.ThisObject && Counter == CounterType.PlusOnePlusOne)
                return worth.ForController(Count * CreatureSacrificeActivationPolicy.CounterBonus);
            return Who is Affected.TriggeringPermanent && Counter == CounterType.PlusOnePlusOne
                && worth.AttackerController is { } recipient
                ? Count * CreatureSacrificeActivationPolicy.CounterBonus
                    * (CardData.ContextOpponents.AreOpposed(worth.Actor, recipient) ? -1 : 1)
                : 0;
        }

        internal override int? ChangedTargetSlot => Who is Affected.Target target ? target.Slot : null;

        internal override Affected? PermanentForFollowingStep() => IsSupport ? null : Who;

        internal override string? PermanentStepWords(string subject, bool continues) =>
            continues && CardText.Families.PutCountersEffectFamily.PrintCounter(Counter, Count,
                onSource: false, bounded: true) is { } counters ? "put " + counters + " on " + subject : null;

        internal override void ProjectBoundStep(ref Players.Agents.BoundStepWorth worth) => worth.Put(this);

        internal override void ProjectSequenceWorth(ref Players.Agents.SequenceWorth worth) => worth.Add(this);

        internal override PutCounters? CountersPlaced() => this;

        internal override Referent NextReferent => Who.AsAntecedent;

        internal override string? SelfWords => Who.SelfWords;

        internal override string? SourceIn(DefinitionSourceWriter writer) => Who.SourceIn(writer) is { } who
            ? writer.Using("Majik.Core.Counters", $"new EffectDef.PutCounters({who}, "
                + $"{CardText.Families.PutCountersEffectFamily.SourceOf(Counter)}, {DefinitionLiterals.Number(Count)}"
                + (IsSupport ? ", IsSupport: true)" : ")")
                + (PlainSingular ? " { PlainSingular = true }" : ""))
            : null;

        internal override IEnumerable<LinkDef> Links => Who.Links;

        internal override Cards.BotIntent Intent => CounterIntent(Counter);

        // At X = 0 there is no new batch to receive counters. Forecast the group already on the battlefield.
        internal override bool HasValueWithoutAnnouncedTokens(Game.GameContext game) =>
            Count > 0 && (Who is not Affected.Each group || game.Self.Zones.Battlefield.CardsView
                .OfType<Permanent>().Any(card => group.Includes(card, game.Self)));

        public override RecipientChange? DescribeRecipientChange() => Count > 0 ? CounterChange(Who, Counter) : null;

        internal override bool HasInstructionValue => Who is Affected.AttachedHost
            && (Counter == CounterType.PlusOnePlusOne || Counter == CounterType.MinusOneMinusOne);

        internal override int InstructionValue(Game.GameContext game, ICard source, Func<Permanent, bool>? givesUp) =>
            HasInstructionValue ? CounterPlacementWorth.ForAttached(game, source, this, givesUp) : 0;

        internal override double ModeWorth(ModeJudge.View view) =>
            Who is Affected.ThisObject && Counter == CounterType.PlusOnePlusOne ? 0.4 * Count : base.ModeWorth(view);

        internal override double SurvivingSourceDamageReward(Players.Player controller) =>
            Who is Affected.ThisObject && Counter == CounterType.PlusOnePlusOne
                ? Count * CreatureSacrificeActivationPolicy.CounterBonus : 0;

        internal override bool HelpsEachWithCounters(int slot) =>
            Who is Affected.Target { Distributive: true } target && target.Slot == slot && DescribeRecipientChange() is { Helps: true };

        internal override int? ResolutionSacrificeValue(EffectContext context, Permanent fodder) =>
            Counter == CounterType.PlusOnePlusOne
                ? CreatureSacrificeActivationPolicy.CounterBonus * Count
                    * Who.Resolve(context).OfType<Permanent>().Count(p => p.Controller == context.Controller && p != fodder)
                : null;

        internal override string? OptionalQuestion(IReadOnlyList<Targeting.TargetSpec> targets)
        {
            if (!ControlledCreatureGroupCountersRow.IsPlacement(this) && !SourceCountersRow.IsMarkerPlacement(this)) return null;
            var session = Grammar.Engine.Start();
            session.UseTargets(targets);
            return new PutCountersEffectFamily().Render(this, session);
        }

        internal long Apply(EffectContext context, bool countOnCreatures = false)
        {
            var recipients = Who.Resolve(context);
            if (Counter == CounterType.Poison && (Who is Affected.TriggeringPlayer || recipients is [Players.Player]))
            {
                var added = recipients is [Players.Player player] ? player.AddCounters(Counter, Count, context.Controller) : 0;
                return countOnCreatures ? 0 : added;
            }
            return CountersService.AddTogether(recipients, Counter, Count, context.Controller, countOnCreatures);
        }

        internal override ValueTask Resolve(EffectContext context)
        {
            Apply(context);
            return ValueTask.CompletedTask;
        }
    }

    /// <summary>Put an amount of counters measured once at resolution (CR 107.1b, 122.6, 608.2h).</summary>
    internal sealed record PutCountedCounters(Affected Who, CounterType Counter, QuantityDef Count) : EffectDef
    {
        internal override TriggerOffer EventAmountNeeds => Count.EventAmountOffer;

        internal override string? EventAmountWords => Count is QuantityDef.TriggeringEventAmount
            ? new SourceCountersRow().Render(this, Grammar.Engine.Start()) : null;

        internal override string? SelfWords => Who.SelfWords;

        internal override string? OptionalQuestion(IReadOnlyList<Targeting.TargetSpec> targets) =>
            Who is Affected.ThisObject && QuantityDef.TriggeringEventAmount.IsDamage(Count)
                ? new SourceCountersRow().Render(this, Grammar.Engine.Start()) : null;

        internal override IEnumerable<LinkDef> Links => Who.Links;

        internal override Cards.BotIntent Intent => CounterIntent(Counter);

        public override RecipientChange? DescribeRecipientChange() =>
            Count.Printed is <= 0 ? null : CounterChange(Who, Counter);

        internal override bool ReadsAnnouncedX => Count == QuantityDef.AnnouncedX;

        internal override string? SourceIn(DefinitionSourceWriter writer) =>
            Who.SourceIn(writer) is { } who && Count.SourceIn(writer) is { } count
                ? writer.Using("Majik.Core.Counters", $"new EffectDef.PutCountedCounters({who}, "
                    + $"{CardText.Families.PutCountersEffectFamily.SourceOf(Counter)}, {count})")
                : null;

        internal override ValueTask Resolve(EffectContext context) =>
            PutOnSelected(context, Who, Counter, Count.Evaluate(context));
    }

    private static Cards.BotIntent CounterIntent(CounterType counter) =>
        counter == CounterType.MinusOneMinusOne ? Cards.BotIntent.Removal : Cards.BotIntent.Buff;

    // CR 122.1a, 122.1b: a +1/+1 or -1/-1 counter, or a keyword counter for a keyword worth having.
    private static RecipientChange? CounterChange(Affected who, CounterType counter)
    {
        if (counter == CounterType.Shield) return new(who, true, false, AddsShield: true);
        if (counter == CounterType.MinusOneMinusOne) return new(who, false, false);
        // CR 122.1d: a stun counter keeps the chosen permanent tapped.
        if (counter == CounterType.Stun && who is Affected.Target) return new(who, false, false);
        return counter == CounterType.PlusOnePlusOne
            || Layers.CounterRules.Keyword(counter) is { } keyword && GrantKeywords.IsGood(keyword)
                ? new(who, true, false) : null;
    }

    private static ValueTask PutOnSelected(EffectContext context, Affected who, CounterType counter, int count)
    {
        CountersService.AddTogether(who.Resolve(context), counter, count, context.Controller);
        return ValueTask.CompletedTask;
    }

    /// <summary>CR 205.1b, 400.7, 611.2a and 613.1d–g. Animate the same object through cleanup.
    /// RetainedType records an explicit retention sentence. The type change is additive, so it
    /// preserves all existing card types, supertypes and noncreature subtypes. ReplaceCreatureSubtypes is
    /// for "[creature types] artifact creature" only: any other wording keeps the creature types too.</summary>
    public sealed record AnimateSelf(int Power, int Toughness, Seq<CardSubtype> Subtypes, Seq<ManaColor> Colors,
        Seq<string> Keywords, Seq<CardType> AddedTypes, bool ReplaceCreatureSubtypes, CardType? RetainedType = null,
        bool DurationLast = false, bool AllCreatureTypes = false) : EffectDef
    {
        /// <summary>"With all creature types" (CR 205.3m). The list is read from the whole card pool once a
        /// process: when the card is defined, not in the middle of the first resolution.</summary>
        public bool AllCreatureTypes { get; init; } = AllCreatureTypes && CreatureTypes.AllSubtypes.Count > 0;

        /// <summary>The quoted activated ability the animated permanent has for as long as it is animated
        /// (CR 113.2c, 611.2c, 613.1f).</summary>
        internal ActivatedAbilityDef? Grants { get; init; }

        internal override ValueTask Resolve(EffectContext context)
        {
            if (context.CurrentSource is not { IsPresentOnBattlefield: true } source
                || source.ActiveEffects is not { } effects)
                return ValueTask.CompletedTask;

            using var change = Fx.ChangeTogether(effects);
            effects.Register(AllCreatureTypes
                ? TypeEffects.AnimationOfEveryCreatureType(source, Keywords)
                : TypeEffects.Animation(source, Subtypes, Keywords,
                    extraTypes: AddedTypes, replaceCreatureSubtypes: ReplaceCreatureSubtypes));
            if (Colors.Count != 0)
                effects.Register(ColorEffects.BecomesColors(source, Colors));
            effects.Register(PtEffects.AnimatedBasePt(source, Power, Toughness));
            if (Grants is not null)
                effects.Register(AbilityEffects.Gains(source, StaticActivatedAbilityGrant.Granted(Grants)));
            return ValueTask.CompletedTask;
        }
    }
}
