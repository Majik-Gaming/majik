using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>"exile target card from a graveyard. If it was a [type] card, ..." as a spell (CR 608.2b, 608.2c, 608.2h): the
/// target is a creature card, and the life totals show which branch happened. A copy takes the only target first, so the
/// original does nothing.</summary>
internal sealed class ExileGraveyardByTypeSpellGame : BoardSpellGame
{
    private const string Start = "exile target card from a graveyard. If it was a ";

    internal override string Row => "exile-graveyard-by-type";
    internal override bool SharesItsBoardWithMutants => true;
    internal override string Words => Start + "creature card, you gain 3 life. Otherwise, you draw a card";
    internal override IEnumerable<string> OtherWords =>
    [
        Start + "land card, you gain 3 life. Otherwise, you draw a card",
        Start + "creature card, you gain 4 life. Otherwise, you draw a card",
        "exile target card from your graveyard. If it was a creature card, you gain 3 life",
    ];

    private protected override Board Arrange(TestGame game, IReadOnlyList<Player> casters, Player foe, string words)
    {
        var chosen = game.Place(foe, "Grizzly Bears", ZoneType.Graveyard);
        var other = game.Place(foe, "Island", ZoneType.Graveyard);
        var creature = words.StartsWith(Start + "creature ", StringComparison.Ordinal);
        var gained = int.Parse(words.Split(" you gain ")[1].Split(' ')[0], System.Globalization.CultureInfo.InvariantCulture);
        var expected = game.Players.Select(seat => seat.LifeTotal
            + (creature && ReferenceEquals(seat, casters[^1]) ? gained : 0));
        return new(() => $"{chosen.Zone},{other.Zone},{string.Join(",", game.Players.Select(seat => seat.LifeTotal))}",
            $"{ZoneType.Exile},{ZoneType.Graveyard},{string.Join(",", expected)}")
        {
            Chosen = [chosen],
        };
    }
}
