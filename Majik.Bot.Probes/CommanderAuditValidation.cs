namespace Majik.Bot.Probes;

internal static class CommanderAuditValidation
{
    internal static Dictionary<(string Deck, int Seats), CommanderAuditRow> ValidateAggregate(CommanderAuditReport aggregate)
    {
        var decks = Matrix(aggregate.Decks, row => (row.Deck, row.Seats));
        foreach (var row in decks.Values)
        {
            if (row.Cards != 100 || row.DistinctCards is < 1 or > 100 || row.DistinctRefusedCards > row.DistinctCards
                || row.ProblemCounts is null || row.ProblemCounts.Any(count => count is null || count.Count <= 0 || !Enum.IsDefined(count.Kind))
                || row.ProblemCounts.Select(count => count.Kind).Distinct().Count() != row.ProblemCounts.Count)
                throw new InvalidDataException("The aggregate audit has invalid deck rows or problem counts.");

            var problems = row.ProblemCounts.Sum(count => (long)count.Count);
            // DeckCheck partitions distinct card names between the two refusal kinds, once per card.
            var refused = row.ProblemCounts.Where(count => CommanderAdmission.IsCardRefusal(count.Kind)).Sum(count => (long)count.Count);
            if (row.ProblemCount != problems || row.DistinctRefusedCards != refused || row.FormatProblemCount != problems - refused)
                throw new InvalidDataException("The aggregate audit has inconsistent deck problem counts.");
        }

        if (decks.Values.GroupBy(row => row.Deck, StringComparer.Ordinal)
            .Any(group => group.Select(row => row.DistinctCards).Distinct().Count() != 1))
            throw new InvalidDataException("The tables disagree on the stock deck card counts.");

        if (aggregate.Tables is null || !aggregate.Tables.Select(table => table?.Seats ?? 0).Order().SequenceEqual([2, 4]))
            throw new InvalidDataException("The aggregate audit must include totals for both seat counts.");
        foreach (var table in aggregate.Tables)
        {
            var rows = decks.Values.Where(row => row.Seats == table.Seats).ToArray();
            if (table.AdmittedDecks != rows.Count(row => row.Admitted) || table.DistinctRefusedCards < rows.Max(row => row.DistinctRefusedCards)
                || table.DistinctRefusedCards > rows.Sum(row => row.DistinctRefusedCards))
                throw new InvalidDataException("The aggregate audit has inconsistent seat totals.");
        }
        return decks;
    }

    internal static Dictionary<(string Deck, int Seats), T> Matrix<T>(IReadOnlyList<T>? rows,
        Func<T, (string Deck, int Seats)> key) where T : class
    {
        var matrix = new Dictionary<(string Deck, int Seats), T>();
        foreach (var row in rows ?? [])
        {
            if (row is null)
                throw new InvalidDataException("The audit matrix has an empty deck row.");
            var table = key(row);
            if (table.Seats is not (2 or 4) || !StockCommanderLists.Names.Contains(table.Deck, StringComparer.Ordinal) ||
                !matrix.TryAdd(table, row))
                throw new InvalidDataException("The audit matrix has an unknown or repeated deck and seat.");
        }
        if (matrix.Count != StockCommanderLists.Names.Count() * 2)
            throw new InvalidDataException("The audit matrix requires all four stock decks at both seat counts.");
        return matrix;
    }
}
