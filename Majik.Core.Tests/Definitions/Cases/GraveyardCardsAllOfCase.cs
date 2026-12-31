using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class GraveyardCardsAllOfCase : RecordCase<GraveyardCards.AllOf>
{
    protected override GraveyardCards.AllOf Make() => new(DamagedPlayers.Each);

    internal override IEnumerable<object> Different() => [new GraveyardCards.AllOf(DamagedPlayers.Opponents), new GraveyardCards.AllOf(DamagedPlayers.Each, ExplicitCards: true)];

    internal override IEnumerable<RefusedDefinition> Refused() =>
        [Refuse(() => new GraveyardCards.AllOf(DamagedPlayers.You))];
}
