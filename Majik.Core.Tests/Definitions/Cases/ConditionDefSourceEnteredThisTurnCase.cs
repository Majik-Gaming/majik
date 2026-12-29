using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class ConditionDefSourceEnteredThisTurnCase : RecordCase<ConditionDef.SourceEnteredThisTurn>
{
    protected override ConditionDef.SourceEnteredThisTurn Make() => new("this land");

    internal override IEnumerable<object> Different() =>
        [new ConditionDef.SourceEnteredThisTurn("this creature"), new ConditionDef.SourceEnteredThisTurn("this land", true)];
}
