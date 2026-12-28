using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

internal sealed class ReturnGraveyardArrivalsSpellGame : BoardSpellGame
{
    internal const string Partition = "return-graveyard-arrivals";
    internal override string Row => Partition;
    internal override string Words =>
        "return to the battlefield all permanent cards in your graveyard that were put there from the battlefield this turn";

    internal override IEnumerable<string> OtherWords =>
    [
        Words.Replace("from the battlefield", "from anywhere", StringComparison.Ordinal),
        Words.Replace("this turn", "last turn", StringComparison.Ordinal),
    ];

    private protected override Board Arrange(TestGame game, IReadOnlyList<Player> casters, Player foe, string words)
    {
        var anyone = words.StartsWith("each player", StringComparison.Ordinal)
            || words.StartsWith("put onto", StringComparison.Ordinal);
        var owners = words.StartsWith("each player", StringComparison.Ordinal);
        var stale = game.Place(casters[0], "Hill Giant", ZoneType.Graveyard);
        var cards = game.Players.Select(player =>
        {
            var card = game.Place(player, "Grizzly Bears");
            ScenarioKit.Leave(game, card);
            return (Player: player, Card: card);
        }).ToArray();

        return new(() => stale.Zone == ZoneType.Graveyard && cards.All(row =>
        {
            if (!anyone && !casters.Contains(row.Player)) return row.Card.Zone == ZoneType.Graveyard;
            return row.Card.Zone == ZoneType.Battlefield
                && row.Card.Controller == (owners || !anyone ? row.Player : casters[^1]);
        }) ? "recent arrivals returned" : "different cards or controllers", "recent arrivals returned");
    }
}
