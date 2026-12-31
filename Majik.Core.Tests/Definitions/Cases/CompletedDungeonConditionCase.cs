using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class CompletedDungeonConditionCase : RecordCase<ConditionDef.CompletedDungeon>
{
    protected override ConditionDef.CompletedDungeon Make() => new();
}
