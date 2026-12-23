using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText.Families;

/// <summary>The source gets +N/+N until end of turn (CR 514.2).</summary>
internal sealed class SourcePumpRow : TriggerInstructionRow
{
    internal override string Id => "source-pump";
    internal override TriggerOffer Needs(EffectDef effect) => Changes((effect as EffectDef.ModifyPt)?.Who);
    internal override bool Records(EffectDef effect) => effect is EffectDef.ModifyPt;
    internal override bool Matches(EffectDef effect) => effect is EffectDef.ModifyPt pump && IsPump(pump);

    internal static bool IsPump(EffectDef.ModifyPt pump) =>
        pump is { Who: Affected.ThisObject, Power: QuantityDef.Fixed, Toughness: QuantityDef.Fixed }
        && pump.Duration == DurationDef.UntilEndOfTurn;
}
