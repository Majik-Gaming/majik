using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;

namespace Majik.Core.Definitions;

public abstract partial record QuantityDef
{
    /// <summary>Compute with signed characteristics before applying the final instruction (CR 107.1b, 608.2h).</summary>
    internal sealed record BodyArithmetic(QuantityDef Power, QuantityDef Toughness, bool Difference) : QuantityDef
    {
        internal override TriggerOffer EventAmountOffer => Power.EventAmountOffer | Toughness.EventAmountOffer;
        internal override TriggerOffer ObjectAmountOffer => Power.ObjectAmountOffer | Toughness.ObjectAmountOffer;
        internal override bool ReadsTargetSlot => Power.ReadsTargetSlot || Toughness.ReadsTargetSlot;
        internal override bool RequiresCreatureTarget => Power.RequiresCreatureTarget || Toughness.RequiresCreatureTarget;
        internal override string PrintedObjectAmount => Difference ? ObjectAmountWords.BodyDifference : ObjectAmountWords.BodySum;
        internal override int Evaluate(EffectContext context) => Combine(Power.Evaluate(context), Toughness.Evaluate(context));

        internal override int? ForecastOnTarget(Permanent target) =>
            Power.ForecastOnTarget(target) is int power && Toughness.ForecastOnTarget(target) is int toughness
                ? Combine(power, toughness) : null;
        internal override int? ForecastFromFiring(Abilities.TriggeredAbility firing) =>
            Power.ForecastFromFiring(firing) is int power && Toughness.ForecastFromFiring(firing) is int toughness
                ? Combine(power, toughness) : null;

        internal override int? FromLastTargetView(ObjectSnapshot last) => Combine(last.Power, last.Toughness);

        private int Combine(int power, int toughness) => Difference ? Math.Abs(power - toughness) : power + toughness;

        internal override string? SourceIn(DefinitionSourceWriter writer) =>
            Power.SourceIn(writer) is { } power && Toughness.SourceIn(writer) is { } toughness
                ? $"new QuantityDef.BodyArithmetic({power}, {toughness}, Difference: {(Difference ? "true" : "false")})" : null;
    }
}
