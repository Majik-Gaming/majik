using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>CR 701.10a, 613.4c: the source's effective power as this resolves supplies the adjustment.</summary>
internal sealed class DoubleSourcePowerRow : TriggerInstructionRow
{
    internal override string Id => "double-source-power";
    internal override bool Records(EffectDef effect) => effect is EffectDef.DoublePowerAndToughness { PowerOnly: true };
    internal override bool Matches(EffectDef effect) => effect is EffectDef.DoublePowerAndToughness
        { PowerOnly: true, Who: Affected.ThisObject };
    internal override TriggerOffer Needs(EffectDef effect) => TriggerOffer.SourcePermanent;
}
