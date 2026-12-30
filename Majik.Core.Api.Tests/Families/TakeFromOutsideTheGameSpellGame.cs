using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Every seat keeps a card of the named kind and one of another outside the game. Whoever controls the spell takes
/// theirs of the kind, and nobody else's card moves (CR 109.5, 400.11b). "Or choose a face-up card in exile" is played with
/// the card there and none of the kind outside (CR 406.3).</summary>
internal sealed class TakeFromOutsideTheGameSpellGame : BoardSpellGame
{
    internal override string Row => "take-from-outside-the-game";
    internal override string Words =>
        "you may reveal an artifact or enchantment card you own from outside the game and put it into your hand";
    internal override IEnumerable<string> OtherWords =>
        ["you may reveal an artifact or enchantment card you own from outside the game and put it onto the battlefield",
         "you may reveal an artifact or enchantment card an opponent owns from outside the game and put it into your hand",
         "you may put a card you own from outside the game into your graveyard"];

    // The card of the kind the words name, and one the words leave.
    internal static (string Eligible, string? Other) CardsFor(string words) => words switch
    {
        _ when words.Contains("Eldrazi", StringComparison.Ordinal) => ("Thought-Knot Seer", "Grizzly Bears"),
        _ when words.Contains("artifact or enchantment", StringComparison.Ordinal) => ("Pacifism", "Grizzly Bears"),
        _ when words.Contains("creature or land", StringComparison.Ordinal) => ("Forest", "Shock"),
        _ when words.Contains("multicolored", StringComparison.Ordinal) => ("Lightning Helix", "Grizzly Bears"),
        _ when words.Contains("sorcery", StringComparison.Ordinal) => ("Pyroclasm", "Grizzly Bears"),
        _ when words.Contains("instant", StringComparison.Ordinal) => ("Counterspell", "Grizzly Bears"),
        _ => ("Grizzly Bears", null),
    };

    private protected override Board Arrange(TestGame game, IReadOnlyList<Player> casters, Player foe, string words)
    {
        var (eligible, other) = CardsFor(words);
        var from = words.Contains("face-up", StringComparison.Ordinal) ? ZoneType.Exile : ZoneType.Sideboard;
        var placed = game.Players.Select(seat => (
            Seat: seat,
            Card: game.Place(seat, eligible, from),
            Left: other is null ? null : game.Place(seat, other, ZoneType.Sideboard))).ToArray();
        return new(
            () => string.Join(",", placed.Select(p => $"{p.Seat.Name}:{p.Card.Zone}:{p.Left?.Zone}")),
            string.Join(",", placed.Select(p =>
                $"{p.Seat.Name}:{(casters.Contains(p.Seat) ? ZoneType.Hand : from)}:{(p.Left is null ? null : ZoneType.Sideboard)}")));
    }
}
