using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>"untap target ...", up to one, two or three of them (CR 701.26b): chosen as the ability is put on the stack
/// (CR 603.3d) and asked again as it resolves (CR 608.2b); several change together.</summary>
internal sealed class UntapTargetRow : TriggerInstructionRow
{
    internal override string Id => "untap-target";

    internal override bool Records(EffectDef effect) => effect is EffectDef.Untap { Who: Affected.Target };

    internal override bool Matches(EffectDef effect) =>
        effect is EffectDef.Untap { Who: Affected.Target { JoinedSource: null } };

    internal override bool Takes(EffectDef effect, IReadOnlyList<TargetSpec> targets) =>
        targets is [var slot] && slot.Rules is { DistinctFromRequest: null, ControlledByRequest: null } && TapWords.Proved(slot);

    internal override bool Joins(EffectDef effect) => false;

    // CR 603.5: "you may" is chosen as the ability resolves; the target was chosen before.
    internal override bool MayBeOptional(EffectDef effect) => true;
}
