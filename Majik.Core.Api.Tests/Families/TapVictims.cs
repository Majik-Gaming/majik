using System.Text.RegularExpressions;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>"tap ... target ..." and "untap ... target ...", read here from the words and not from the engine's reading:
/// what they may name, how many, and what is left alone (CR 115.1, 701.26).</summary>
internal sealed partial record TapWordsRead(bool Untaps, int Count, bool Other, IReadOnlyList<string> Nouns, string Side)
{
    internal bool CountIsX { get; init; }

    [GeneratedRegex(@"^(?:you may )?(?<verb>tap|untap) (?<count>another |one or two |two |two other |up to one |up to one other |up to two |up to two other |up to three |up to four |up to five |up to six |up to seven |X |up to X )?target "
        + @"(?<noun>.+?)(?<rider> you control| an opponent controls| your opponents control| you don't control| without flying)?$", RegexOptions.IgnoreCase)]
    private static partial Regex Shape();

    internal static TapWordsRead Of(string words)
    {
        var match = Shape().Match(words);
        Assert.True(match.Success, $"'{words}' is no instruction these games know.");
        var count = match.Groups["count"].Value;
        var countIsX = count.EndsWith("X ", StringComparison.Ordinal);
        var nouns = match.Groups["noun"].Value.Split([", or ", ", ", " or ", " and/or "], StringSplitOptions.None)
            .Select(noun => noun.TrimEnd('s')).ToArray();
        return new TapWordsRead(match.Groups["verb"].Value.Equals("untap", StringComparison.OrdinalIgnoreCase),
            countIsX ? BoardSpellGame.X : count.Contains("seven", StringComparison.Ordinal) ? 7 : count.Contains("six", StringComparison.Ordinal) ? 6
                : count.Contains("five", StringComparison.Ordinal) ? 5 : count.Contains("four", StringComparison.Ordinal) ? 4 : count.Contains("three", StringComparison.Ordinal) ? 3
                : count.Contains("two", StringComparison.Ordinal) ? 2 : 1,
            count.Contains("other", StringComparison.Ordinal), nouns, match.Groups["rider"].Value.Trim()) { CountIsX = countIsX };
    }

    /// <summary>The side the words' victims are on: the other player's for "tap" unless the words say otherwise.</summary>
    internal Player SideOf(TestGame game, Player you) => Side == "you control" || (Side.Length == 0 && Untaps)
        ? you : game.Players.First(seat => seat != you);

    /// <summary>Permanents of <paramref name="seat"/> the words name, one of each noun in turn, in the state the words change.</summary>
    internal Permanent[] Put(TestGame game, Player seat, int count) => [.. Enumerable.Range(0, count).Select(i =>
    {
        var noun = Nouns[i % Nouns.Count];
        var made = noun switch
        {
            "nonland permanent" => TapNouns.Fodder(game, seat, "creature", i + 10),
            "noncreature artifact" => (Permanent)game.Place(seat, "Darksteel Relic"),
            _ => TapNouns.Fodder(game, seat, noun, i + 10),
        };
        made.ClearSummoningSickness();
        if (Untaps) made.Tap();
        return made;
    })];

    /// <summary>The first <paramref name="changed"/> of <paramref name="victims"/> changed and no other.</summary>
    internal void Check(IReadOnlyList<Permanent> victims, int changed)
    {
        Assert.All(victims.Take(changed), victim => Assert.Equal(!Untaps, victim.IsTapped));
        Assert.All(victims.Skip(changed), victim => Assert.Equal(Untaps, victim.IsTapped));
    }
}

internal static class TapVictims
{
    internal static Permanent[] PutTypeWitnesses(TestGame game, Player seat) =>
        [.. new[] { "creature", "land", "artifact", "enchantment" }.Select((noun, index) => TapNouns.Fodder(game, seat, noun, index + 20))];

    internal static void CheckTypes(TapWordsRead read, IReadOnlyList<Permanent> witnesses, IReadOnlyList<object> offered)
    {
        foreach (var witness in witnesses)
            Assert.Equal(read.Nouns.Any(noun => TapNouns.Names(noun, witness)), offered.Contains(witness));
    }

    /// <summary>What the words may name, each set of picks queued as the choice of one trigger.</summary>
    internal static Permanent[] Arrange(TestGame game, Player you, string head, string words, int triggers,
        bool chooseFromLegalTargets = false)
    {
        var read = TapWordsRead.Of(words);
        // "an opponent controls" in the head is the only side watched beside yours; the victims take the other one.
        var seat = read.Side.Length == 0 && head.Contains("an opponent controls", StringComparison.Ordinal) ? you : read.SideOf(game, you);
        var victims = read.Put(game, seat, triggers * read.Count);
        foreach (var chosen in victims.Chunk(read.Count))
        {
            if (chooseFromLegalTargets)
            {
                // A mutation can change the legal side. Let it act and let the board check detect the difference.
                game.Script(you).QueueTargetChoice(request => chosen.All(request.LegalCandidates.Contains)
                    ? [.. chosen]
                    : [.. request.LegalCandidates.Take(request.MinTargets)]);
            }
            else game.Script(you).QueueTargets([.. chosen]);
        }
        return victims;
    }
}

/// <summary>The lands of "untap up to N lands": yours and another player's, all tapped, and the seat picks them in this order.
/// </summary>
internal static class TappedLands
{
    private static readonly string[] Numbers = ["zero", "one", "two", "three", "four", "five", "six", "seven"];

    internal static int Count(string words) => Array.FindIndex(Numbers, n => words.Contains($" {n} land", StringComparison.Ordinal));

    /// <summary>One more than the words take, the last an opponent's.</summary>
    internal static Permanent[] Put(TestGame game, Player you, int most)
    {
        var foe = game.Players.First(seat => seat != you);
        Permanent[] lands = [.. Enumerable.Range(0, most + 1).Select(i => (Permanent)game.Place(i < most ? you : foe, "Forest"))];
        foreach (var land in lands) land.Tap();
        foreach (var land in lands) game.Script(you).QueueFromBattlefield(options => options.Contains(land) ? land : null);
        return lands;
    }

    internal static void Check(IReadOnlyList<Permanent> lands, int untapped)
    {
        Assert.All(lands.Take(untapped), land => Assert.False(land.IsTapped));
        Assert.All(lands.Skip(untapped), land => Assert.True(land.IsTapped));
    }
}
