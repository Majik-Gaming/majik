using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class QuantityDefLifeGainedThisTurnCase : RecordCase<QuantityDef.LifeGainedThisTurn>
{
    protected override QuantityDef.LifeGainedThisTurn Make() => new();
}
