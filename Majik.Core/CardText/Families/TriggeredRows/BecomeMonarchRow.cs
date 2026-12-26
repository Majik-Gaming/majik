using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>"you become the monarch" (CR 726.3): the controller of the ability, who keeps the crown if they have it
/// already (CR 726.3).</summary>
internal sealed class BecomeMonarchRow : TriggerInstructionRow
{
    internal override string Id => "become-monarch";

    internal override bool Records(EffectDef effect) => effect is EffectDef.BecomeMonarch;

    internal override bool Matches(EffectDef effect) => effect is EffectDef.BecomeMonarch;

    internal override bool Joins(EffectDef effect) => true;
}
