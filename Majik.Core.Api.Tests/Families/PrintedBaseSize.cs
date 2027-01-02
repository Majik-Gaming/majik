using System.Globalization;
using System.Text.RegularExpressions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Layers;
using Majik.Core.Layers.Legacy;
using Majik.Core.Players;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The printed pair and an independent expectation at the end of layer 7b (CR 208.4b, 613.4b).</summary>
internal readonly partial record struct PrintedBaseSize(int Power, int Toughness)
{
    internal const string Words = @"\bwith base power and toughness ([0-9]+)/([0-9]+)\b";
    private const string ControlledNoun = @"^creatures? you control " + Words + "$";

    [GeneratedRegex(Words, RegexOptions.CultureInvariant)]
    internal static partial Regex Phrase();

    [GeneratedRegex(ControlledNoun, RegexOptions.CultureInvariant)]
    private static partial Regex CountedNoun();

    internal static PrintedBaseSize? Of(string words) => Read(Phrase().Match(words));

    internal static PrintedBaseSize? Counted(string words) => Read(CountedNoun().Match(words));

    private static PrintedBaseSize? Read(Match match) => match.Success
        ? new(int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture),
            int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture))
        : null;

    internal static CharacteristicsView LayerBoundary(Majik.Core.Game.Game game)
    {
        var capture = LegacyBoard.Capture(game);
        return LayerEngine.ComputeThrough(capture.Board, capture.Effects, Sublayer.PtSet);
    }

    internal bool Matches(CharacteristicsView boundary, Permanent permanent) =>
        boundary.TryGet(permanent.Ref, out var body) && body.Types.Contains(CardType.Creature)
        && body.Power == Power && body.Toughness == Toughness;

    internal IEnumerable<(WatchedCreatureFixtures.Creature Body, bool Fits)> Witnesses(WatchedCreatureFixtures.Creature body)
    {
        var fit = body with { Power = Power, Toughness = Toughness, Counter = CounterType.PlusOnePlusOne };
        yield return (fit, true);
        yield return (fit with { Power = Power + 1 }, false);
        yield return (fit with { Toughness = Toughness + 1 }, false);
        if (Power > 0 && Toughness > 0)
            yield return (fit with { Power = Power - 1, Toughness = Toughness - 1 }, false);
    }

    internal void Arrange(TestGame game)
    {
        var neighbors = Witnesses(new()).ToArray();
        foreach (var (player, index) in game.Players.Select((player, index) => (player, index)))
        {
            foreach (var (body, _) in neighbors) body.Place(game, player);
            // Each seat has a different count. An adjacent size has at most one witness besides the source.
            for (var i = 0; i < index + 2; i++) neighbors[0].Body.Place(game, player);
        }
    }
}
