using System.Reflection;
using Majik.Core.Api.Tests.Families;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.TestSupport;
using Xunit.Sdk;

namespace Majik.Core.Api.Tests.WholeCards;

/// <summary>A printed line of a card that a whole-card game cannot show: it names the card, the line and the family.</summary>
public sealed class WholeCardFailure(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>What of a card was played: the lines by their family's games, and the lines a card's own test proves.</summary>
public sealed record Played(int ByFamily, int ByOwnTest);

/// <summary>
/// The kit (majik.project: whole-card games made from the card's lines). It reads a card's record, asks the family that
/// cites each line for its game and plays it. Nothing here names a card: the cards are those the records and the families
/// give. A line no family cites is proved by the card's own test, which the record names; a line a family cites whose test
/// class gives no <see cref="IPlaysLine"/> fails.
/// </summary>
public static class WholeCards
{
    private static readonly Lazy<IReadOnlyDictionary<string, IPlaysLine>> Games = new(() =>
    {
        var games = new Dictionary<string, IPlaysLine>(StringComparer.Ordinal);
        foreach (var type in FamilyLines.Sources)
        {
            if (type.GetProperty("LineGame", BindingFlags.Static | BindingFlags.Public)?.GetValue(null) is not IPlaysLine game) continue;
            foreach (var family in FamilyLines.DeclaredFamilies(type)) games.Add(family, game);
        }
        return games;
    });

    /// <summary>The line game of each family that has one, by family name.</summary>
    public static IReadOnlyDictionary<string, IPlaysLine> LineGames => Games.Value;

    /// <summary>One printed line of a card: the family citing it, or none for a line a card's own test proves.</summary>
    internal sealed record Line(int Number, string Text, WholeLineFamily? Family, string? Citation, bool Proved = true);

    /// <summary>The printed lines of the card as its record proves them, line 0 left out (the characteristics proof).</summary>
    internal static IReadOnlyList<Line> LinesOf(string card)
    {
        if (!CardRecords.All.TryGetValue(card, out var record)) return [];
        return [.. record.Lines.Where(l => l.Line > 0).Select(l =>
        {
            var citation = l.ProvedBy.FirstOrDefault(p => p.StartsWith(CardRecords.FamilyProofPrefix, StringComparison.Ordinal));
            if (citation is null) return new Line(l.Line, l.Text, null, null, l.IsProved);
            var name = citation[CardRecords.FamilyProofPrefix.Length..citation.IndexOf('(', StringComparison.Ordinal)];
            // Several families may cite under one name (a predefined token's): the one whose games play this line.
            var citing = FamilyRegistry.LineFamilies.Where(f => f.CitationNames.Contains(name)).ToList();
            var family = citing.Count == 1 ? citing[0]
                : citing.FirstOrDefault(f => f.LinesOf(card).Any(found => found.Line == l.Line))
                    ?? throw new WholeCardFailure($"{card}, line {l.Line}: no family cites it as '{name}'.");
            return new Line(l.Line, l.Text, family, citation);
        })];
    }

    /// <summary>What stops the kit playing the card whole, one sentence for each such line, naming card, line and family;
    /// none when it can.</summary>
    internal static IEnumerable<string> Blockers(string card, IReadOnlyList<Line> lines, IReadOnlyDictionary<string, IPlaysLine> games)
    {
        foreach (var line in lines)
        {
            if (!line.Proved)
                yield return $"{card}, line {line.Number}: no family and no test of its own proves it, so nothing plays it.";
            else if (line.Family is not { } family) continue;
            else if (!games.ContainsKey(family.Name))
                yield return $"{card}, line {line.Number} ({family.Name}): the family's test class gives no LineGame.";
            else if (Declines(card, line, games[family.Name]))
                yield return $"{card}, line {line.Number} ({family.Name}): the family's games do not play this card's line.";
        }
    }

    // The family has a line game, and it does not play this card's line.
    private static bool Declines(string card, Line line, IPlaysLine game) =>
        !game.CanPlay(card) || line.Family!.LinesOf(card).All(found => found.Line != line.Number);

    // Every playable card with a printed line, with its lines.
    private static readonly Lazy<IReadOnlyList<(string Card, IReadOnlyList<Line> Lines, IReadOnlyList<string> Blockers)>> Playable = new(() =>
    [
        .. CardRecords.All.Keys.Order(StringComparer.Ordinal)
            // A reversible printing is played whole as its card.
            .Where(card => EmbeddedCardRepository.Shared.GetByName(card)?.IsAnotherPrinting != true
                && CardImplementation.RefusalOf(card) is null)
            .Select(card => (card, lines: LinesOf(card)))
            .Where(c => c.lines.Count > 0)
            .Select(c => (c.card, c.lines, (IReadOnlyList<string>)[.. Blockers(c.card, c.lines, LineGames)])),
    ]);

    private static readonly Lazy<IReadOnlyList<string>> Selected = new(() =>
        [.. Playable.Value.Where(c => c.Blockers.Count == 0 && c.Lines.Any(l => l.Family is not null)).Select(c => c.Card)]);

    /// <summary>The playable cards the kit plays whole: every one with a line a family cites, all of whose lines can be
    /// played. A card whose lines are all proved by its own tests has nothing for the kit to add.</summary>
    public static IReadOnlyList<string> Cards => Selected.Value;

    /// <summary>The playable cards with a printed line: those the kit plays, those it cannot, and those whose lines their
    /// own tests prove.</summary>
    internal static IReadOnlySet<string> PlayableCards => Playable.Value.Select(c => c.Card).ToHashSet(StringComparer.Ordinal);

    /// <summary>The playable cards with a line that a family's game does not play, though the family has a game: the rows
    /// of <c>whole-card-declined.tsv</c>.</summary>
    internal static IReadOnlyList<(string Family, string Card)> Declined =>
    [
        .. (from card in Playable.Value
            from line in card.Lines
            where line.Proved && line.Family is { } family && LineGames.TryGetValue(family.Name, out var game)
                && Declines(card.Card, line, game)
            select (line.Family!.Name, card.Card)).Distinct(),
    ];

    /// <summary>The playable cards the kit cannot play whole, with what stops it. They are allowed by
    /// <c>whole-card-not-played.tsv</c>, which only falls.</summary>
    public static IReadOnlyDictionary<string, IReadOnlyList<string>> NotPlayed =>
        Playable.Value.Where(c => c.Blockers.Count > 0).ToDictionary(c => c.Card, c => c.Blockers, StringComparer.Ordinal);

    /// <summary>Plays every printed line of the card. Fails on a line nobody can play, and on a game that built no such
    /// card: a line is never counted as played when nothing was.</summary>
    public static Task<Played> Play(string card) => Play(card, LineGames);

    /// <summary>Plays every printed line of the card in games of at least four seats (CR 102.2, 102.3).</summary>
    public static async Task PlayAtFourSeats(string card)
    {
        using var four = Table.SeatAtLeast(4);
        using var elsewhere = TestGame.AtLeastSeats(WrittenForTwo(card) ? 2 : 4);
        var games = Table.CountGames();
        await Play(card);
        if (games.Value <= 0) throw new WholeCardFailure($"{card}: no game was opened at four seats.");
    }

    // A partner's game seats commanders of its own, and a counted size is read after an attack that ends a game of two but
    // not one of four, where the cleanup discard (CR 514.1) changes the count. Their other lines still have four seats.
    private static bool WrittenForTwo(string card) =>
        LinesOf(card).Any(line => line.Family?.Name is "partner" or "counted-size");

    /// <param name="made">Told of each such card as it is built for a game, before anything is played: a test takes an ability
    /// off a card that has no definition to alter.</param>
    internal static async Task<Played> Play(string card, IReadOnlyDictionary<string, IPlaysLine> games, Action<Card>? made = null)
    {
        var lines = LinesOf(card);
        if (lines.Count == 0) throw new WholeCardFailure($"{card} has no printed line to play.");
        if (Blockers(card, lines, games).FirstOrDefault() is { } blocker) throw new WholeCardFailure(blocker);
        var own = lines.Count(l => l.Family is null);
        var played = 0;
        foreach (var group in lines.Where(l => l.Family is not null).GroupBy(l => l.Family!))
        {
            var family = group.Key;
            var numbers = string.Join(", ", group.Select(l => l.Number));
            var where = $"{card}, line {numbers} ({family.Name})";
            var game = games[family.Name];
            var claimed = family.LinesOf(card);
            var found = group.Select(l => claimed.First(f => f.Line == l.Number)).ToList();

            var built = 0;
            // A caller's own audit still hears of every card: a game it counts may be one of these.
            var heard = ConstructionAudit.Current?.BuiltForGame;
            using var faults = EngineDiagnostics.Collect();
            try
            {
                using (ConstructionAudit.Begin(one =>
                {
                    heard?.Invoke(one);
                    if (!IsThe(card, one)) return;
                    built++;
                    if (one is Card it) made?.Invoke(it);
                }))
                    await game.Play(card, found);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                throw new WholeCardFailure($"{where}: {e.Message}", e);
            }
            if (built == 0) throw new WholeCardFailure($"{where}: its game built no {card}, so nothing was played.");
            // Asked family by family: a game that expects a refusal does not excuse a fault in another line's game.
            if (!game.ExpectsContainedFaults && faults.Faults.Count > 0)
                throw new WholeCardFailure($"{where}: the engine reported contained fault(s): {string.Join("; ", faults.Faults)}");
            played += found.Count;
        }

        return new Played(played, own);
    }

    private static bool IsThe(string card, ICard made) =>
        made.Name == card || card.StartsWith(made.Name + " //", StringComparison.Ordinal);
}
