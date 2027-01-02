using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Targeting;
using Majik.Core.CardText.Families;
using Majik.Core.Players;
using Majik.Core.CardText;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>A counted amount fixes one value for the resolution instructions it governs
    /// (CR 107.1b, 107.3c, 611.2d). A negative value for an additive bonus is floored
    /// as in CR 107.1b's Chameleon Colossus example.</summary>
    internal sealed record WhereX(QuantityDef Amount, EffectDef Then) : EffectDef
    {
        internal CountedSentence.Placement? AmountPlacement { get; init; }
        internal bool Domain { get; init; }
        internal bool Converge { get; init; }
        internal bool SweepSubject { get; init; }

        // A power and toughness change takes no card and no life, so its count is not read for either question.
        private bool IsTurnChange => TurnChangeRows.Of(this) is not null;

        internal override EffectDef ChangeAbout(Affected who) => this with { Then = Then.ChangeAbout(who) };

        internal override (ModifyPt Pump, QuantityDef.Scaled? Count)? BlockSizeProjection() =>
            Amount is QuantityDef.Scaled { Inner: QuantityDef.CreaturesBlockingIt } counted && Then is ModifyPt pump
                ? (pump, counted) : null;

        internal override TriggerOffer EventAmountNeeds => Amount.EventAmountOffer | Then.EventAmountNeeds;

        internal override bool ReadsAnnouncedX => false;
        internal override Players.Agents.SweepForecast.Forecast? ForecastSweep(Game.GameContext game, ICard source,
            Costs.IAlternativeCost? alternative) => Then is DealDamage { Recipient: Affected.Each } hit
                ? Players.Agents.SweepForecast.OfCounted(Amount, hit, game, source, alternative) : null;

        // The count may want colors from the payment (converge).
        internal override Payments.PaymentPreference? PaymentWish => Amount.PaymentWish ?? Then.PaymentWish;

        internal override bool ReadsCastSpellPower => Then.ReadsCastSpellPower;

        internal override IEnumerable<EffectDef> InnerEffects => [Then];

        internal override bool NamesTriggeringCast => Then.NamesTriggeringCast;

        internal override IEnumerable<LinkDef> Links => Then.Links;

        internal override Cards.BotIntent Intent =>
            AmountPlacement is not null && TurnChangeRows.Of(this) is { Who: Affected.Target } change
                ? change is { Power: <= 0, Toughness: <= 0, Keywords.Length: 0 } ? Cards.BotIntent.Removal
                    : change is { Power: >= 0, Toughness: >= 0 }
                        ? Cards.BotIntent.Buff | Cards.BotIntent.CombatTrick | Cards.BotIntent.BenefitsTarget
                        : Then.Intent
                : Then.Intent;

        internal override string? SelfWords => Then.SelfWords ?? Amount.ObjectAmountSelf;

        internal override DealDamage? CountedDamage()
        {
            if (AmountPlacement is null) return null;
            if (Then is DealDamage { Amount: QuantityDef.X } damage) return damage;
            return AmountPlacement == CountedSentence.Placement.DefinedX && Then is Instructions
            {
                Steps: [DealDamage { Amount: QuantityDef.X } hit, GainLife { Amount: QuantityDef.X }],
                Joins: [StepJoin.And], Subjects.Count: 0,
            } ? hit : null;
        }

        internal override WhereX? CountedDamageAt(int slot) =>
            CountedDamage()?.Recipient is Affected.Target target && target.Slot == slot ? this : null;

        public override RecipientChange? DescribeRecipientChange() =>
            CountedDamage()?.DescribeRecipientChange();

        internal override Targeting.TargetSpec? MustDamage(IReadOnlyList<Targeting.TargetSpec> targets) =>
            CountedDamage()?.MustDamage(targets);

        internal override string? OptionalQuestion(IReadOnlyList<Targeting.TargetSpec> targets) =>
            DamageRow.CountedQuestion(this, targets)
            ?? (ObjectAmountWords.Print(Amount) is not null && IsTurnChange
                ? TurnChangeRows.Question(this, targets) : null);

        public override int CardsTakenFromLibrary(LibraryTakeProbe probe, Player player) =>
            IsTurnChange || CountedDamage() is not null ? 0
                : Then.CardsTakenFromLibrary(probe with { X = Math.Max(0, Amount.Evaluate(probe.Context())) }, player);

        internal override bool IncludesDamage(Func<DealDamage, bool> includes) => Then.IncludesDamage(includes);

        public override bool TakesLife() => Then.TakesLife();

        public override int LifeChange(LibraryTakeProbe probe, Player player) =>
            IsTurnChange ? 0 : Then.LifeChange(probe with { X = Math.Max(0, Amount.Evaluate(probe.Context())) }, player);

        internal override string? SourceIn(DefinitionSourceWriter writer) => Write(writer, Then.SourceIn(writer));

        internal override string? SourceInCastTrigger(DefinitionSourceWriter writer) =>
            Write(writer, Then.SourceInCastTrigger(writer));

        private string? Write(DefinitionSourceWriter writer, string? effect) =>
            effect is not null && Amount.SourceIn(writer) is { } amount
                ? $"new EffectDef.WhereX({amount},\n                {effect})" + PrintedSource(writer)
                : null;

        private string PrintedSource(DefinitionSourceWriter writer) => AmountPlacement is { } position
            ? writer.Using("Majik.Core.CardText.Families", $" {{ AmountPlacement = CountedSentence.Placement.{position}"
                + (Domain ? ", Domain = true" : "") + (Converge ? ", Converge = true" : "") + (SweepSubject ? ", SweepSubject = true" : "") + " }")
            : "";

        // "It gets +1/+1 for each other creature" excludes the recipient the trigger named (CR 608.2h).
        private bool CountsOtherThanRecipient =>
            Then is ModifyPt { Who: Affected.TriggeringPermanent } && Amount.AsCounted?.Expression is Layers.Quantity.CountOf
            { Selector: ZoneSelector { Filter: ObjectFilter.And(_, ObjectFilter.NotTheSource) } };

        internal int? BattlefieldAmount(LiveScope scope, Permanent? recipient)
        {
            if (Amount.AsCounted is not { Expression: Layers.Quantity.CountOf { Selector: ZoneSelector } count } counted)
                return null;
            if (CountsOtherThanRecipient)
                scope = new LiveScope(recipient, scope.You, scope.Effects);
            return (counted.Each ?? 1) * LiveDefinition.Evaluate(count, scope);
        }

        internal override ValueTask Resolve(EffectContext context) => Then.Resolve(Bind(context));

        internal override InstructionResultKind? ProducedResult => Then.ProducedResult;

        internal override ValueTask<InstructionResult> ResolveRecording(EffectContext context) =>
            Then.ResolveRecording(Bind(context));

        private EffectContext Bind(EffectContext context)
        {
            var amount = CountsOtherThanRecipient && context.Resolution.TriggeringObject?.OnTheBattlefield is { } recipient
                ? BattlefieldAmount(context.PermanentScope, recipient) ?? Amount.Evaluate(context)
                : Amount.Evaluate(context);
            return context.WithX(Math.Max(0, amount));
        }
    }
}
