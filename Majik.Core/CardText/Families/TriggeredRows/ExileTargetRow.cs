using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>
/// "exile target ...", "exile up to one target ...", several targets (CR 701.13a): chosen, rechecked and moved as
/// <see cref="DestroyTargetRow"/>'s are. The instruction keeps any duration with the exile (CR 610.3),
/// including when it is one step of several. Indestructible does not stop exile (CR 702.12b).
/// </summary>
internal sealed class ExileTargetRow : TriggerInstructionRow
{
    internal override string Id => "exile-target";

    internal override InstructionHost JoinedHosts => InstructionHost.Activation;
    internal override IReadOnlyList<string> JoinedWords { get; } = ["exile "];

    internal override bool Records(EffectDef effect) => effect is EffectDef.Exile;

    internal override bool Matches(EffectDef effect) =>
        effect is EffectDef.Exile { Who: Affected.Target { JoinedSource: null } };

    internal override bool Takes(EffectDef effect, IReadOnlyList<TargetSpec> targets) => Several(targets, ZoneType.Battlefield)
        || effect is EffectDef.Exile { UntilSourceLeaves: not null }
            && targets is [var target] && target == TargetSpec.CreatureDefendingPlayerControls;

    internal override bool Joins(EffectDef effect) => true;

    // CR 603.5: "you may" is chosen as the ability resolves; the target was chosen before.
    internal override bool MayBeOptional(EffectDef effect) => true;
}
