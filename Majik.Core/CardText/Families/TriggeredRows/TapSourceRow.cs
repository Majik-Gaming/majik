using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>Tap the source permanent if it is still the same object. An already tapped permanent does
/// not become tapped again, and a control change leaves its identity intact (CR 400.7, 603.2e, 701.26a).</summary>
internal sealed class TapSourceRow : TriggerInstructionRow
{
    internal const string Partition = "tap-source";
    internal override string Id => Partition;
    internal override bool Records(EffectDef effect) => effect is EffectDef.Tap { Who: Affected.ThisObject };
    internal override bool Matches(EffectDef effect) => effect is EffectDef.Tap
        { Who: Affected.ThisObject { PrintedReference: not null and not SelfReference.Mark } };
    internal override TriggerOffer Needs(EffectDef effect) => Changes(((EffectDef.Tap)effect).Who);
    internal override bool Joins(EffectDef effect) => false;
    internal override bool MayBeOptional(EffectDef effect) => true;
}
