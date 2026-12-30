using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>"tap target ...", up to one, two or three of them (CR 701.26a): chosen as the ability is put on the stack
/// (CR 603.3d) and asked again as it resolves (CR 608.2b); several change together.</summary>
internal sealed class TapTargetRow : TriggerInstructionRow
{
    internal override string Id => "tap-target";

    internal override InstructionHost JoinedHosts => InstructionHost.Activation;
    internal override IReadOnlyList<string> JoinedWords { get; } = ["tap "];
    internal override bool MatchesJoined(EffectDef effect) => Matches(effect);

    internal override bool Records(EffectDef effect) => effect is EffectDef.Tap { Who: Affected.Target };

    internal override bool Matches(EffectDef effect) =>
        effect is EffectDef.Tap { Who: Affected.Target { JoinedSource: null } };

    internal override bool Takes(EffectDef effect, IReadOnlyList<TargetSpec> targets) =>
        targets is [var slot] && slot.Rules is { DistinctFromRequest: null, ControlledByRequest: null } && TapWords.Proved(slot);

    internal override bool Joins(EffectDef effect) => false;

    // CR 603.5: "you may" is chosen as the ability resolves; the target was chosen before.
    internal override bool MayBeOptional(EffectDef effect) => true;
}
