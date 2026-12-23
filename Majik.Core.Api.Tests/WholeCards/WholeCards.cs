using System.Reflection;
using Majik.Core.Api.Tests.Families;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Game;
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

    private static readonly Lazy<IReadOnlyList<string>> Selected = new(() =>
    [
        .. CardRecords.All.Keys.Order(StringComparer.Ordinal).Where(card =>
        {
            var lines = LinesOf(card);
            return lines.Any(l => l.Family is { } family && LineGames.TryGetValue(family.Name, out var game)
                    && family.LinesOf(card).Any(found => found.Line == l.Number && game.SelectsCard(found)))
                && CardImplementation.RefusalOf(card) is null;
        }),
    ]);

    /// <summary>The playable cards the kit plays whole: those with a line whose family asks for it.</summary>
    public static IReadOnlyList<string> Cards => Selected.Value;

    /// <summary>Plays every printed line of the card. Fails on a line nobody can play, and on a game that built no such
    /// card: a line is never counted as played when nothing was.</summary>
    public static Task<Played> Play(string card) => Play(card, LineGames);

    internal static async Task<Played> Play(string card, IReadOnlyDictionary<string, IPlaysLine> games)
    {
        var lines = LinesOf(card);
        if (lines.Count == 0) throw new WholeCardFailure($"{card} has no printed line to play.");
        if (lines.FirstOrDefault(l => !l.Proved) is { } open)
            throw new WholeCardFailure($"{card}, line {open.Number}: no family and no test of its own proves it, so nothing plays it.");
        var own = lines.Count(l => l.Family is null);
        var played = 0;
        foreach (var group in lines.Where(l => l.Family is not null).GroupBy(l => l.Family!))
        {
            var family = group.Key;
            var numbers = string.Join(", ", group.Select(l => l.Number));
            var where = $"{card}, line {numbers} ({family.Name})";
            if (!games.TryGetValue(family.Name, out var game))
                throw new WholeCardFailure($"{where}: the family's test class gives no LineGame.");
            var claimed = family.LinesOf(card);
            var found = group.Select(l => claimed.FirstOrDefault(f => f.Line == l.Number)
                ?? throw new WholeCardFailure($"{card}, line {l.Number} ({family.Name}): the family's games do not play this card's line."))
                .ToList();

            var built = 0;
            // A caller's own audit still hears of every card: a game it counts may be one of these.
            var heard = ConstructionAudit.Current?.BuiltForGame;
            using var faults = EngineDiagnostics.Collect();
            try
            {
                using (ConstructionAudit.Begin(made =>
                {
                    heard?.Invoke(made);
                    built += IsThe(card, made) ? 1 : 0;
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
