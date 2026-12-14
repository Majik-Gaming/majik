namespace Majik.Core.Api.Tests.Catalog;

/// <summary>
/// #5889 — what a unit of <c>next.tsv</c> unlocks: the refused cards that would be playable if that unit alone were done.
/// A card needs every one of its blockers, so a card with two counts for neither; it is counted for the pair instead
/// (<c>pairs.tsv</c>).
/// </summary>
internal static class CatalogUnlocks
{
    /// <summary>The unit of the cards that are new to the pool with no card definition (#4633).</summary>
    public const string Definition = "definition";

    public const string DefinitionText = "needs a definition";

    /// <summary>One row on a printed line: the unit that would do it, whether it is already family proved, and the node
    /// readings of it.</summary>
    internal sealed record LineRow(string Unit, bool FamilyProved, IReadOnlyList<string> Nodes);

    /// <summary>One printed line of a card (line 0 left out).</summary>
    /// <param name="Proved">The card's current done record proves the line.</param>
    /// <param name="Read">A family proof would claim the line once the card's other lines are proved.</param>
    internal sealed record Line(bool Proved, bool Read, IReadOnlyList<LineRow> Rows);

    /// <summary>One card a player's game refuses.</summary>
    /// <param name="Held">Something no unit of the list does keeps it refused: a family proof's entry that leaves the card
    /// out, an open line no unit would prove, or characteristics (line 0) that do not hold.</param>
    /// <param name="Rows">The row units and families its open lines need, each once.</param>
    /// <param name="Nodes">The node readings its open lines need, each once.</param>
    internal sealed record Card(string Name, bool NeedsDefinition, bool Held, IReadOnlyList<string> Rows, IReadOnlyList<string> Nodes)
    {
        /// <summary>Everything it needs on the row route: the row units and the definition.</summary>
        public IReadOnlyList<string> Blockers => NeedsDefinition ? [.. Rows, Definition] : Rows;
    }

    internal sealed record Tally(IReadOnlyDictionary<string, int> Unlocks, IReadOnlyList<(string First, string Second, int Cards)> Pairs)
    {
        public int Of(string unit) => Unlocks.GetValueOrDefault(unit);
    }

    /// <summary>
    /// What a refused card still needs. A line is open unless its record proves it or a family's proof would claim it. An
    /// open line needs the unit of every row on it that is not family proved; a row "proved (own test)" on another card
    /// proves nothing here, and its unit is no unit of the list. An open line whose rows are all family proved has no unit
    /// that would prove it: the card is held.
    /// </summary>
    internal static Card Of(string name, bool needsDefinition, bool held, IEnumerable<Line> lines)
    {
        var rows = new SortedSet<string>(StringComparer.Ordinal);
        var nodes = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var line in lines)
        {
            if (line.Proved || line.Read) continue;
            var needed = line.Rows.Where(r => !r.FamilyProved).ToList();
            if (needed.Count == 0) held = true;
            foreach (var row in needed)
            {
                rows.Add(row.Unit);
                nodes.UnionWith(row.Nodes);
            }
        }
        return new Card(name, needsDefinition, held, [.. rows], [.. nodes]);
    }

    /// <summary>The counts over the refused cards. Row units (families, candidate rows, the definition) and node readings
    /// are two ways of cutting the same work, so a card counts once on each.</summary>
    internal static Tally Count(IEnumerable<Card> refused, IReadOnlySet<string> units)
    {
        var unlocks = new Dictionary<string, int>(StringComparer.Ordinal);
        var pairs = new Dictionary<(string First, string Second), int>();
        void Unlock(string unit)
        {
            if (units.Contains(unit)) unlocks[unit] = unlocks.GetValueOrDefault(unit) + 1;
        }

        foreach (var card in refused)
        {
            if (card.Held) continue;
            var blockers = card.Blockers;
            if (blockers.Count == 1) Unlock(blockers[0]);
            else if (blockers.Count == 2 && units.Contains(blockers[0]) && units.Contains(blockers[1]))
            {
                var key = string.CompareOrdinal(blockers[0], blockers[1]) < 0 ? (blockers[0], blockers[1]) : (blockers[1], blockers[0]);
                pairs[key] = pairs.GetValueOrDefault(key) + 1;
            }
            if (!card.NeedsDefinition && card.Nodes.Count == 1) Unlock(card.Nodes[0]);
        }
        return new Tally(unlocks, [.. pairs.OrderByDescending(p => p.Value)
            .ThenBy(p => p.Key.First, StringComparer.Ordinal).ThenBy(p => p.Key.Second, StringComparer.Ordinal)
            .Select(p => (p.Key.First, p.Key.Second, p.Value))]);
    }
}
