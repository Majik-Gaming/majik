using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class ConditionDefDepartedWithoutCase : RecordCase<ConditionDef.DepartedWithout>
{
    protected override ConditionDef.DepartedWithout Make() => new(ConditionDef.DepartureFact.Blocking);
}
