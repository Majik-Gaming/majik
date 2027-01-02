using Majik.Core.CardText.Families;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Majik.Core.CardText;

namespace Majik.Core.Definitions;

/// <summary>An effect whose words may print "until end of turn" first.</summary>
internal interface IPrintsDurationFirst
{
    bool DurationFirst { get; }

    /// <summary>The same effect, printed with the duration in the place said.</summary>
    EffectDef Printing(bool durationFirst);
}

public abstract partial record EffectDef
{
    /// <summary>"Gets +N/+N until end of turn": the affected creatures get the power and
    /// toughness the two numbers give, each fixed once as the instruction resolves
    /// (CR 608.2h) and registered as a layer 7c effect (CR 613.4c) that ends in cleanup
    /// (CR 514.2).</summary>
    public sealed record ModifyPt : EffectDef, IChangesAGroup, IPrintsDurationFirst
    {
        internal override TriggerOffer EventAmountNeeds => Power.EventAmountOffer | Toughness.EventAmountOffer;

        private static readonly Affected.Each CreaturesYouControl =
            new(Selector.Permanents(ObjectFilter.Is(CardType.Creature) & ObjectFilter.YouControl));

        internal static ModifyPt CreaturesYouControlUntilEndOfTurn(int power, int toughness) =>
            new(CreaturesYouControl, new QuantityDef.Fixed(power), new QuantityDef.Fixed(toughness), DurationDef.UntilEndOfTurn);

        public ModifyPt(Affected who, QuantityDef power, QuantityDef toughness, DurationDef duration)
        {
            ArgumentNullException.ThrowIfNull(who);
            ArgumentNullException.ThrowIfNull(power);
            ArgumentNullException.ThrowIfNull(toughness);
            if (duration != DurationDef.UntilEndOfTurn && duration is not DurationDef.Conditional)
                throw new ArgumentException("Only a timed or conditional power and toughness change is built.", nameof(duration));
            Who = who;
            Power = power;
            Toughness = toughness;
            Duration = duration;
        }

        // CR 107.3a: "-X" takes the announced X as "+X" does.
        internal override bool ReadsAnnouncedX => Power.XMultiplier is not (null or 0) || Toughness.XMultiplier is not (null or 0);

        internal override int? ChangedTargetSlot => Who is Affected.Target target ? target.Slot : null;

        internal override EffectDef? OfEarlierTarget(int slot) =>
            Who is Affected.Target ? new ModifyPt(new Affected.Target(slot), Power, Toughness, Duration) : null;

        internal override ModifyPt? AnnouncedPump() => this;

        internal override (ModifyPt Pump, QuantityDef.Scaled? Count)? BlockSizeProjection() => (this, null);

        public Affected Who { get; }

        public QuantityDef Power { get; }

        public QuantityDef Toughness { get; }

        public DurationDef Duration { get; }

        /// <summary>A printed fact: "Until end of turn, ..." stands before the instruction. Nothing that resolves reads it.</summary>
        internal bool DurationFirst { get; init; }

        bool IPrintsDurationFirst.DurationFirst => DurationFirst;

        EffectDef IPrintsDurationFirst.Printing(bool durationFirst) => this with { DurationFirst = durationFirst };

        internal override string? OptionalQuestion(IReadOnlyList<Targeting.TargetSpec> targets) =>
            CardText.Families.TurnChangeRows.Question(this, targets);

        internal override EffectDef ChangeAbout(Affected who) =>
            new ModifyPt(who, Power, Toughness, Duration) { DurationFirst = DurationFirst };

        internal override Referent NextReferent => Who.AsAntecedent;

        internal override string? SelfWords => Who.SelfWords ?? (Duration as DurationDef.Conditional)?.SourceWords;

        internal override string? SourceIn(DefinitionSourceWriter writer) =>
            writer.Duration(Duration) is { } lasts && Who.SourceIn(writer) is { } who
            && Power.SourceIn(writer) is { } power && Toughness.SourceIn(writer) is { } toughness
                ? $"new EffectDef.ModifyPt({who}, {power}, {toughness}, {lasts})" + (DurationFirst ? " { DurationFirst = true }" : "") : null;

        internal override IEnumerable<LinkDef> Links => Who.Links;

        public override XGroup? DescribeXGroup() => Who is Affected.Each each
            && Toughness is QuantityDef.Negated negated && negated.Inner == QuantityDef.AnnouncedX
            ? new XGroup(each, XGroupTakes.Shrink) : null;

        public override RecipientChange? DescribeRecipientChange()
        {
            if (Power.Printed is not { } p || Toughness.Printed is not { } t
                || p == 0 && t == 0 || (long)p * t < 0) return null;
            return new(Who, p >= 0 && t >= 0, Duration == DurationDef.UntilEndOfTurn, Shrink: Math.Max(0, -t));
        }

        internal override Players.Agents.BotPolicies.AimPrice PriceOfAim(object aimed, bool itself, bool optional, int side) =>
            new(false, Names(Who, itself) && Toughness is QuantityDef.Fixed { Value: var more } ? more : 0, 0, 0);

        internal override void ProjectDepartureWorth(ref Players.Agents.DepartureWatchValue worth,
            in Players.Agents.DepartureForecast departure)
        {
            if (departure.Frame.If is not null && Who is Affected.Target { Slot: var slot }
                && departure.Frame.Targets.Count > slot && DescribeRecipientChange() is { Shrink: > 0 } change)
                worth.Benefit(departure.Watcher,
                    departure.Conditions.HarmfulTarget(departure, departure.Frame.Targets[slot], change.Shrink));
        }

        internal override Cards.BotIntent Intent =>
            Who is not Affected.Target || DescribeRecipientChange() is not { } change ? Cards.BotIntent.Buff | Cards.BotIntent.CombatTrick
            : change.Helps ? Cards.BotIntent.Buff | Cards.BotIntent.CombatTrick | Cards.BotIntent.BenefitsTarget
            : Cards.BotIntent.Removal;

        // CR 611.2c: resolve the group once before any registration changes the battlefield.
        internal override ValueTask Resolve(EffectContext context) => Change(context, Who.Resolve(context));

        ValueTask IChangesAGroup.Change(EffectContext context, IReadOnlyList<object> group) => Change(context, group);

        private ValueTask Change(EffectContext context, IReadOnlyList<object> group)
        {
            if (Duration != DurationDef.UntilEndOfTurn && Duration is not DurationDef.Conditional)
                throw new NotSupportedException($"A {Duration.GetType().Name} duration is not supported.");
            var power = Power.Evaluate(context);
            var toughness = Toughness.Evaluate(context);
            if (power == 0 && toughness == 0) return ValueTask.CompletedTask;
            using var change = Affecting.ChangeTogether(group);
            foreach (var affected in group)
            {
                if (Affecting.Permanent(affected, Who) is not { } creature) continue;
                creature.ActiveEffects!.Register(PtEffects.Pump(creature, power, toughness, Duration,
                    context.CurrentSource, context.Controller), context.Resolution);
            }
            return ValueTask.CompletedTask;
        }
    }
}
