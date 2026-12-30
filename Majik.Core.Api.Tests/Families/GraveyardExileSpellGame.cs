using Majik.Core.CardText.Families;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

internal sealed class GraveyardExileSpellGame : BoardSpellGame
{
    internal override string Row => ExileGraveyardRow.Key;
    internal override string Words => "exile target card from a graveyard";
    internal override bool SharesItsBoardWithMutants => true;

    internal override IEnumerable<string> OtherWords =>
        ["exile target card from a graveyard at random", "exile target card from graveyards instead"];

    private protected override Board Arrange(TestGame game, IReadOnlyList<Player> casters, Player foe, string words)
    {
        var count = words.StartsWith("exile X ", StringComparison.OrdinalIgnoreCase) ? X
            : words.Contains("three target cards", StringComparison.Ordinal) ? 3 : 1;
        var cards = Enumerable.Range(0, count).Select(_ => game.Place(foe, "Grizzly Bears", ZoneType.Graveyard)).ToArray();
        var own = game.Place(casters[0], "Island", ZoneType.Graveyard);
        var all = words.Contains("all graveyards", StringComparison.OrdinalIgnoreCase);
        return new(() => $"{cards.Count(card => card.Zone == ZoneType.Exile)},{own.Zone}",
            $"{count},{(all ? ZoneType.Exile : ZoneType.Graveyard)}")
        {
            Chosen = all ? [] : cards,
        };
    }
}
