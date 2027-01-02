using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;

namespace Majik.Core.Definitions;

public abstract partial record QuantityDef
{
    /// <summary>The mana value of the legal permanent target at resolution (CR 202.3e, 608.2b, 708.2a).</summary>
    internal sealed record TargetPermanentManaValue(int Slot) : QuantityDef
    {
        internal override bool ReadsTargetSlot => true;

        public bool SaysThatPermanent { get; init; }

        public TargetNoun Noun { get; init; }

        internal override string PrintedObjectAmount => Noun != TargetNoun.Its
            ? $"that {Noun.ToString().ToLowerInvariant()}'s mana value"
            : SaysThatPermanent ? ObjectAmountWords.PermanentManaValue : ObjectAmountWords.ItsManaValue;

        internal override string TokenBatchObjectWords => PrintedObjectAmount;

        internal override int? ForecastOnTarget(Permanent target) => target.GetEffectiveManaValue();

        internal override int? FromLastTargetView(ObjectSnapshot last) => last.DamageCharacteristics?.ManaValue;

        internal override int Evaluate(EffectContext context) =>
            context.Target(Slot) switch
            {
                Permanent { IsPresentOnBattlefield: true } target => target.GetEffectiveManaValue(),
                ObjectSnapshot { DamageCharacteristics: { } known } => known.ManaValue,
                _ => 0,
            };

        internal override string SourceIn(DefinitionSourceWriter writer) =>
            $"new QuantityDef.TargetPermanentManaValue({DefinitionLiterals.Number(Slot)})"
            + (Noun != TargetNoun.Its ? $" {{ Noun = TargetNoun.{Noun} }}" : SaysThatPermanent ? " { SaysThatPermanent = true }" : "");
    }
}
