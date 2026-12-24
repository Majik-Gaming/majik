using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>"return target ... to its owner's hand", "up to one target", two targets or up to two (CR 400.3): chosen as the
/// ability is put on the stack (CR 603.3d) and asked again as it resolves (CR 608.2b); two go together.</summary>
internal sealed class ReturnTargetRow : TriggerInstructionRow
{
    internal override string Id => "return-target";

    internal override bool Records(EffectDef effect) => effect is EffectDef.ReturnToOwnersHand { Who: Affected.Target };

    internal override bool Matches(EffectDef effect) =>
        effect is EffectDef.ReturnToOwnersHand { Who: Affected.Target { JoinedSource: null } };

    internal override bool Takes(EffectDef effect, IReadOnlyList<TargetSpec> targets) => DestroyTargetRow.OneOrTwo(targets);

    internal override bool Joins(EffectDef effect) => false;

    // CR 603.5: "you may" is chosen as the ability resolves; the target was chosen before.
    internal override bool MayBeOptional(EffectDef effect) => true;
}
