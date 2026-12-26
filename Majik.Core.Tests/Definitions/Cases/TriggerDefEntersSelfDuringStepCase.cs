using Majik.Core.Definitions;
using Majik.Core.StateMachine;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class TriggerDefEntersSelfDuringStepCase : RecordCase<TriggerDef.EntersSelfDuringStep>
{
    protected override TriggerDef.EntersSelfDuringStep Make() => new(StepStateType.DeclareAttackers, "this creature");
}
