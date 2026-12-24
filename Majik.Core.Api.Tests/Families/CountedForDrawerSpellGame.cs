using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The games of the counted-for-drawer row: each seat has its own number of creature cards in its graveyard.</summary>
internal sealed class CountedForDrawerSpellGame : BoardSpellGame
{
    internal override string Row => "counted-for-drawer";
    internal override string Words => "each player draws a card for each creature card in their graveyard";
    internal override IEnumerable<string> OtherWords =>
        ["each player draws a card for each creature card in your graveyard", "each player draws a card for each creature card", "target player draws a card for each creature card in their graveyard"];

    private protected override Board Arrange(TestGame game, IReadOnlyList<Player> casters, Player foe, string words)
    {
        var seats = game.Players.ToList();
        foreach (var player in seats)
        {
            for (var i = 0; i <= seats.IndexOf(player); i++) Put(game, player, "Grizzly Bears", ZoneType.Graveyard);
            Put(game, player, "Island", ZoneType.Graveyard);
        }

        return DrawnBoard.Of(game, p => (seats.IndexOf(p) + 1) * casters.Count);
    }

    private static void Put(TestGame game, Player player, string name, ZoneType zone) => game.Place(player, name, zone);
}
