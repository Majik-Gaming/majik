using Majik.Core.Definitions;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>Self entry announces the group before priority (CR 603.3d); a self phase-out can also follow one's end step.</summary>
internal sealed class PhaseOutRow : TriggerInstructionRow
{
    internal override string Id => "phase-out";
    internal override bool Records(EffectDef effect) => effect is EffectDef.PhaseOut;
    internal override bool Matches(EffectDef effect) => effect is EffectDef.PhaseOut { Who: Affected.ThisObject or Affected.Target };
    internal override bool Joins(EffectDef effect) => false;

    internal override bool AcceptsEvent(TriggerDef trigger, EffectDef effect, ConditionDef? condition) =>
        condition is null && (trigger is TriggerDef.EntersSelf
            || trigger is TriggerDef.YourStep { Step: StepStateType.End }
                && effect is EffectDef.PhaseOut { Who: Affected.ThisObject });

    internal override bool Takes(EffectDef effect, IReadOnlyList<TargetSpec> targets) =>
        PhaseOutEffectFamily.Accepts((EffectDef.PhaseOut)effect, targets);

    internal override TriggerOffer Needs(EffectDef effect) => ((EffectDef.PhaseOut)effect).Who switch
    {
        Affected.ThisObject source => Changes(source),
        Affected.Target { JoinedSource: { } source } => Changes(source),
        _ => TriggerOffer.None,
    };
}
