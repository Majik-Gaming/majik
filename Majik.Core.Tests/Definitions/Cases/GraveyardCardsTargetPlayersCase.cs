using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class GraveyardCardsTargetPlayersCase : RecordCase<GraveyardCards.TargetPlayers>
{
    protected override GraveyardCards.TargetPlayers Make() => new(0);

    internal override IEnumerable<object> Different() => [new GraveyardCards.TargetPlayers(1)];
}
