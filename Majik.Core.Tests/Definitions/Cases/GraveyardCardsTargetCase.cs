using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class GraveyardCardsTargetCase : RecordCase<GraveyardCards.Target>
{
    protected override GraveyardCards.Target Make() => new(0);

    internal override IEnumerable<object> Different() => [new GraveyardCards.Target(1)];
}
