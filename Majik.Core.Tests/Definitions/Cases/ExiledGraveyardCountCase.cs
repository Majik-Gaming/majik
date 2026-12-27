using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class ExiledGraveyardCountCase : RecordCase<QuantityDef.ExiledGraveyardCount>
{
    protected override QuantityDef.ExiledGraveyardCount Make() => new(ExiledGraveyardFilter.Creature);

    internal override IEnumerable<object> Different() => [new QuantityDef.ExiledGraveyardCount(ExiledGraveyardFilter.Any)];
}
