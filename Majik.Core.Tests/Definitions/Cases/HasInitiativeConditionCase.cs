using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class HasInitiativeConditionCase : RecordCase<ConditionDef.HasInitiative>
{
    protected override ConditionDef.HasInitiative Make() => new();
}
