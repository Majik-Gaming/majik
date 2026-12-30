using Majik.Core.CardText;
using Majik.Core.Players;

namespace Majik.Core.Definitions;

public abstract partial record QuantityDef
{
    /// <summary>The public size of a targeted player's hand as the effect resolves (CR 402.3, 608.2h).</summary>
    public sealed record TargetHandSize(int Slot) : QuantityDef
    {
        internal override bool ReadsTargetSlot => true;

        internal override int Evaluate(EffectContext context) =>
            context.Target(Slot) is Player { HasLost: false } player ? player.Zones.Hand.Count : 0;

        internal override string SourceIn(DefinitionSourceWriter writer) =>
            $"new QuantityDef.TargetHandSize({DefinitionLiterals.Number(Slot)})";
    }
}
