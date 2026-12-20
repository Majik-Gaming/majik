using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class NontokenCreaturesDiedThisTurnCase : RecordCase<QuantityDef.NontokenCreaturesDiedThisTurn>
{
    protected override QuantityDef.NontokenCreaturesDiedThisTurn Make() => new();
}
