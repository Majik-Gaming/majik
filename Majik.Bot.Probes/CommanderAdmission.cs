using Majik.Core.Api;
using Majik.Core.CardData;
using Majik.Core.Rules;

namespace Majik.Bot.Probes;

/// <summary>The production Commander admission check shared by the audit and full-game gate.</summary>
public static class CommanderAdmission
{
    public static IReadOnlyList<DeckProblem> Problems(CommanderGateDeck deck, ICardRepository cards, int seats) =>
        DeckCheck.Problems(deck.List, [], GameFormat.Commander, cards, seats);

    /// <summary>
    /// Prepares a fixture deck for the check: a list made from printings repeats a basic land, one row each, so
    /// rows of one card are added up into one. The copies stay the same, so a second copy of any other card is
    /// still refused (CR 903.5b). A commander row, and a row with no copies, is not merged into the others.
    /// </summary>
    public static CommanderGateDeck MergeRows(CommanderGateDeck deck, ICardRepository cards) => deck with
    {
        List = deck.List
            .GroupBy(entry => (Name: CanonicalName(cards, entry.Name).ToUpperInvariant(), entry.IsCommander, entry.Count > 0))
            .Select(rows => rows.First() with { Count = rows.Sum(entry => entry.Count) })
            .ToArray(),
    };

    public static CommanderAuditResult Audit(StockCommanderLists stock, string revision, ICardRepository cards) =>
        Audit(stock, revision, cards, Problems);

    internal static CommanderAuditResult Audit(StockCommanderLists stock, string revision, ICardRepository cards,
        Func<CommanderGateDeck, ICardRepository, int, IReadOnlyList<DeckProblem>> check)
    {
        int[] seats = [2, 4];
        var inspected = (from deck in stock.Decks
                         from seatCount in seats
                         select Inspect(deck, seatCount, cards, check(deck, cards, seatCount))).ToArray();
        var rows = inspected.Select(row => row.Summary).ToArray();
        var tables = seats.Select(seatCount =>
        {
            var atTable = inspected.Where(row => row.Summary.Seats == seatCount).ToArray();
            return new CommanderAuditTable(seatCount, atTable.Count(row => row.Summary.Admitted),
                atTable.SelectMany(row => RefusedCards(row.Details.Problems)).Distinct(StringComparer.Ordinal).Count());
        }).ToArray();

        var summary = new CommanderAuditReport(revision, stock.ManifestSetId, rows, tables);
        return new CommanderAuditResult(summary, inspected.Select(row => row.Details).ToArray());
    }

    internal static (CommanderAuditRow Summary, CommanderAuditDetail Details) Inspect(CommanderGateDeck deck, int seats,
        ICardRepository cards, IReadOnlyList<DeckProblem> problems)
    {
        var details = problems.Select(problem => new CommanderAuditProblem(problem.Kind,
                problem.CardName is { } name ? CanonicalName(cards, name) : null))
            .OrderBy(problem => problem.Kind).ThenBy(problem => problem.CardName, StringComparer.Ordinal).ToArray();
        var byKind = details.GroupBy(problem => problem.Kind)
            .Select(group => new CommanderProblemCount(group.Key, group.Count())).ToArray();
        var refusalCount = RefusedCards(details).Distinct(StringComparer.Ordinal).Count();
        var distinctCards = DistinctCards(deck, cards);

        return (new CommanderAuditRow(deck.Name, seats, deck.List.Sum(entry => entry.Count), distinctCards, problems.Count,
                details.Count(problem => !IsCardRefusal(problem.Kind)), refusalCount, byKind),
            new CommanderAuditDetail(deck.Name, seats, details));
    }

    internal static int DistinctCards(CommanderGateDeck deck, ICardRepository cards) =>
        deck.List.Select(entry => CanonicalName(cards, entry.Name)).Distinct(StringComparer.Ordinal).Count();

    private static string CanonicalName(ICardRepository cards, string name) => cards.GetByName(name)?.Name ?? name;

    internal static IEnumerable<string> RefusedCards(IEnumerable<CommanderAuditProblem> problems) =>
        problems.Where(problem => IsCardRefusal(problem.Kind)).Select(problem => problem.CardName).OfType<string>();

    internal static bool IsCardRefusal(DeckProblemKind kind) => kind is DeckProblemKind.NotImplemented or DeckProblemKind.NotPlayable;
}

/// <summary>Publishable admission aggregates. Individual card names and problem messages are absent.</summary>
public sealed record CommanderAuditReport(string SourceRevision, string ManifestSetId,
    IReadOnlyList<CommanderAuditRow> Decks, IReadOnlyList<CommanderAuditTable> Tables)
{
    public int SchemaVersion => 1;
    public bool AllReady => Decks.Count == 8 && Decks.All(deck => deck.Admitted) &&
        Decks.GroupBy(deck => deck.Deck, StringComparer.Ordinal)
            .All(deck => deck.Select(row => row.Seats).Order().SequenceEqual([2, 4]));
    public bool GamesVerified => false;
}

public sealed record CommanderAuditRow(string Deck, int Seats, int Cards, int DistinctCards, int ProblemCount,
    int FormatProblemCount, int DistinctRefusedCards, IReadOnlyList<CommanderProblemCount> ProblemCounts)
{
    public bool Admitted => ProblemCount == 0;
}

public sealed record CommanderAuditTable(int Seats, int AdmittedDecks, int DistinctRefusedCards);

public sealed record CommanderProblemCount(DeckProblemKind Kind, int Count);

/// <summary>Local diagnostics. These identify cards and omit engine messages that may quote card text.</summary>
public sealed record CommanderAuditProblem(DeckProblemKind Kind, string? CardName);

public sealed record CommanderAuditDetail(string Deck, int Seats, IReadOnlyList<CommanderAuditProblem> Problems);

public sealed record CommanderAuditPrivateReport(string SourceRevision, string ManifestSetId,
    IReadOnlyList<CommanderAuditDetail> Decks);

public sealed record CommanderAuditResult(CommanderAuditReport Summary, IReadOnlyList<CommanderAuditDetail> Details);
