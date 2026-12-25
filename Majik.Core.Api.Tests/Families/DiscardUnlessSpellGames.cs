using Majik.Core.CardText.Families.SpellInstructionRows;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The cards a discarding player holds and takes the way out with in a row's games: one of the kind the words
/// name (CR 608.2d), and two others, so that the discard of one is told from the discard of two.</summary>
internal static class DiscardUnlessTable
{
    private static readonly string[] Numbers = ["", "a", "two", "three", "four"];

    internal static int Number(string word) => word == "X" ? 3 : Array.IndexOf(Numbers, word);

    // A card of each kind that no other line of these games would put in a hand in its place.
    private static string CardOf(string kind) => kind switch
    {
        "an artifact card" => "Mind Stone",
        "a creature card" => "Gray Ogre",
        "an enchantment card" => "Glorious Anthem",
        "a land card" or "a basic land card" => "Wastes",
        "an instant or sorcery card" => "Cancel",
        _ => throw new InvalidOperationException($"No card of the kind {kind}."),
    };

    /// <summary>The kind the words end with.</summary>
    internal static string Kind(string words) => words[(words.LastIndexOf(" discard ", StringComparison.Ordinal) + " discard ".Length)..];

    /// <summary>Puts the card of the kind in the player's hand, once for each spell that will ask, and answers each
    /// question with it.</summary>
    internal static void Hold(TestGame game, Player player, string words, int spells)
    {
        var name = CardOf(Kind(words));
        game.Place(player, "Grizzly Bears", ZoneType.Hand);
        game.Place(player, "Hill Giant", ZoneType.Hand);
        for (var i = 0; i < spells; i++)
        {
            var card = game.Place(player, name, ZoneType.Hand);
            game.Script(player).QueueFromHand(_ => card);
        }
    }

    /// <summary>Each player's hand and library sizes, and how many of the kind's card they still hold.</summary>
    internal static string Seen(TestGame game, string words) => string.Join(" ", game.Players.Select(p =>
        $"{p.Zones.Hand.Count}/{p.Zones.Library.Count}/{p.Zones.Hand.GetCards().Count(c => c.Name == CardOf(Kind(words)))}"));

    internal static string Expect(TestGame game, string words, Func<Player, (int Hand, int Library, int Gone)> change) =>
        string.Join(" ", game.Players.Select(p =>
        {
            var (hand, library, gone) = change(p);
            var held = p.Zones.Hand.GetCards().Count(c => c.Name == CardOf(Kind(words)));
            return $"{p.Zones.Hand.Count + hand}/{p.Zones.Library.Count + library}/{held - gone}";
        }));
}

/// <summary>The games of the draw-discard-unless row: the player draws, then discards one card of the kind instead of two
/// (CR 121.2, 608.2d, 701.9a).</summary>
internal sealed class DrawDiscardUnlessSpellGame : BoardSpellGame
{
    internal override string Row => "draw-discard-unless";
    internal override string Words => "draw three cards. Then discard two cards unless you discard an artifact card";
    internal override IEnumerable<string> OtherWords =>
        ["draw three cards. Then discard two cards", "draw three cards. Then discard a card unless you discard an artifact card",
            "draw three cards. Then discard two cards unless you discard a legendary card"];

    private protected override Board Arrange(TestGame game, IReadOnlyList<Player> casters, Player foe, string words)
    {
        var parts = words.Split(' ');
        var targeted = parts[0] == "target";
        var drawn = DiscardUnlessTable.Number(parts[targeted ? 3 : 1]);
        IReadOnlyList<Player> drawers = targeted ? [.. casters.Select(_ => foe)] : casters;
        foreach (var player in drawers.Distinct())
            DiscardUnlessTable.Hold(game, player, words, drawers.Count(d => d == player));
        var expected = DiscardUnlessTable.Expect(game, words, p =>
        {
            var times = drawers.Count(d => d == p);
            return (times * (drawn - 1), -times * drawn, times);
        });
        return new(() => DiscardUnlessTable.Seen(game, words), expected)
        {
            Chosen = targeted ? [foe] : [], Named = targeted ? [.. game.Players] : null,
        };
    }
}

/// <summary>The games of the target-discards row: the chosen player discards one card of the kind instead of two
/// (CR 608.2d, 701.9a), and nobody else's hand changes.</summary>
internal sealed class TargetDiscardsSpellGame : BoardSpellGame
{
    internal override string Row => "target-discards";
    internal override string Words => "target player discards two cards unless they discard an artifact card";
    internal override IEnumerable<string> OtherWords =>
        ["target player discards two cards", "target player discards two cards at random",
            "target player discards a card unless they discard an artifact card"];

    private protected override Board Arrange(TestGame game, IReadOnlyList<Player> casters, Player foe, string words)
    {
        DiscardUnlessTable.Hold(game, foe, words, casters.Count);
        var expected = DiscardUnlessTable.Expect(game, words,
            p => p == foe ? (-casters.Count, 0, casters.Count) : (0, 0, 0));
        return new(() => DiscardUnlessTable.Seen(game, words), expected) { Chosen = [foe], Named = [.. game.Players] };
    }
}
