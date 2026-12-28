using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>
/// "[this permanent] phases out", "[targets] phase out" and "it and [targets] phase out" (CR 702.26), alone or as a step of a
/// joined instruction. The targets are chosen as the ability is put on the stack (CR 603.3d) and asked again as it resolves
/// (CR 608.2b). The source phases out if it is still that permanent (CR 400.7). Nothing of the event or of an intervening
/// "if" is read, so every event that leaves the source a permanent can supply the first and the last form, and every event
/// the second. "You may have ... phase out" is not read.
/// </summary>
internal sealed class PhaseOutRow : TriggerInstructionRow
{
    internal override string Id => "phase-out";
    internal override bool Records(EffectDef effect) => effect is EffectDef.PhaseOut;
    internal override bool Matches(EffectDef effect) => effect is EffectDef.PhaseOut { Who: Affected.ThisObject or Affected.Target };
    internal override bool Joins(EffectDef effect) => Matches(effect);

    internal override bool Takes(EffectDef effect, IReadOnlyList<TargetSpec> targets) =>
        PhaseOutEffectFamily.Accepts((EffectDef.PhaseOut)effect, targets);

    internal override TriggerOffer Needs(EffectDef effect)
    {
        var who = ((EffectDef.PhaseOut)effect).Who;
        var source = who is Affected.Target target ? target.JoinedSource : who as Affected.ThisObject;
        return source is null ? TriggerOffer.None : Changes(source);
    }
}
