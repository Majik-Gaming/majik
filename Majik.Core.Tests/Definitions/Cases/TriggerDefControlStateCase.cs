using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class TriggerDefControlStateCase : RecordCase<TriggerDef.ControlState>
{
    protected override TriggerDef.ControlState Make() => new(new ConditionDef.YouControlNone(ObjectFilter.Is(CardType.Artifact)));

    internal override IEnumerable<object> Different() =>
        [new TriggerDef.ControlState(new ConditionDef.YouControl(ObjectFilter.Is(CardSubtype.Dwarf)))];
}
