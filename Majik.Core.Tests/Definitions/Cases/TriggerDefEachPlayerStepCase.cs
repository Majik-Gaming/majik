using Majik.Core.Definitions;
using Majik.Core.StateMachine;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class TriggerDefEachPlayerStepCase : RecordCase<TriggerDef.EachPlayerStep>
{
    protected override TriggerDef.EachPlayerStep Make() => new(StepStateType.Draw);
    internal override IEnumerable<object> Different() => [new TriggerDef.EachPlayerStep(StepStateType.End),
        new TriggerDef.EachPlayerStep(StepStateType.End) { Wording = TriggerDef.StepWording.The },
        new TriggerDef.EachPlayerStep(StepStateType.End) { Wording = TriggerDef.StepWording.Each }];
    internal override IEnumerable<RefusedDefinition> Refused() => [Refuse(() => new TriggerDef.EachPlayerStep(StepStateType.Untap))];
}
