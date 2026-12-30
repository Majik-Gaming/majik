using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

public abstract partial record QuantityDef
{
    /// <summary>The current power of the legal creature in a target slot (CR 208.3, 608.2b, 608.2h).</summary>
    internal sealed record TargetPower(int Slot) : QuantityDef
    {
        internal override bool ReadsTargetSlot => true;

        internal bool SaysThatCreature { get; init; }

        internal override string PrintedObjectAmount => SaysThatCreature ? ObjectAmountWords.CreaturePower : ObjectAmountWords.ItsPower;

        internal override int? ForecastOnTarget(Permanent target) => target.GetEffectivePower();

        internal override int Evaluate(EffectContext context) =>
            context.Target(Slot) is Permanent { IsPresentOnBattlefield: true } permanent
                ? permanent.CurrentCreatureBody().Power ?? 0 : 0;

        internal override string SourceIn(DefinitionSourceWriter writer) =>
            $"new QuantityDef.TargetPower({DefinitionLiterals.Number(Slot)})"
            + (SaysThatCreature ? " { SaysThatCreature = true }" : "");
    }
}
