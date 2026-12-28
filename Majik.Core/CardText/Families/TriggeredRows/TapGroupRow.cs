using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>Tap a group at resolution without targeting its members (CR 608.2h, 701.26a).</summary>
internal sealed class TapGroupRow : TriggerInstructionRow
{
    internal override string Id => "tap-group";
    internal override bool Records(EffectDef effect) => effect is EffectDef.Tap { Who: Affected.Each or Affected.ControlledByTarget };
    internal override bool Matches(EffectDef effect) => Records(effect);
    internal override bool Takes(EffectDef effect, IReadOnlyList<TargetSpec> targets) =>
        TapEffectFamily.StandaloneGroupWords(effect, targets) is not null;
    internal override TriggerOffer Needs(EffectDef effect) => TriggerOffer.Source;
}
