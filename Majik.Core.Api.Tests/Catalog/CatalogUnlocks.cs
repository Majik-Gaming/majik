using System.Text.RegularExpressions;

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
    internal sealed record LineRow(string Unit, bool FamilyProved, IReadOnlyList<string> Nodes, string Id = "", bool OwnProved = false);

    /// <summary>One printed line of a card (line 0 left out).</summary>
    /// <param name="Proved">The card's current done record proves the line.</param>
    /// <param name="Read">A family proof would claim the line once the card's other lines are proved.</param>
    internal sealed record Line(bool Proved, bool Read, IReadOnlyList<LineRow> Rows, int Number = 0)
    {
        public bool NamesUnbuiltText { get; init; }
        public bool FamilyException { get; init; }
    }

    [Flags]
    internal enum Hold
    {
        None = 0,
        FamilyException = 1,
        Characteristics = 2,
        NoProofUnit = 4,
    }

    /// <summary>One card a player's game refuses.</summary>
    /// <param name="Rows">The row units and families its open lines need, each once.</param>
    /// <param name="Nodes">The node readings its open lines need, each once.</param>
    internal sealed record Card(string Name, bool NeedsDefinition, IReadOnlyList<string> Rows, IReadOnlyList<string> Nodes)
    {
        public Hold Holds { get; init; }
        public bool Held => Holds != Hold.None;
        public bool NeedsWiring { get; init; }
        public IReadOnlyList<Line> OpenLines { get; init; } = [];
        public IReadOnlyList<string> Missing { get; init; } = [];
        public IReadOnlyList<string> Exceptions { get; init; } = [];
        public bool OnlyOwnProvedRows => Rows.Count > 0
            && OpenLines.SelectMany(l => l.Rows).All(r => r.FamilyProved || r.OwnProved);
        public bool NeedsCompositionOrProof => !Held && !NeedsDefinition && !NeedsWiring && !OnlyOwnProvedRows && Missing.Count == 0;

        /// <summary>Everything it needs on the row route: the row units and the definition.</summary>
        public IReadOnlyList<string> Blockers => NeedsDefinition ? [.. Rows, Definition] : Rows;
    }

    internal sealed record Tally(IReadOnlyDictionary<string, int> Unlocks, IReadOnlyList<(string First, string Second, int Cards)> Pairs)
    {
        public int Of(string unit) => Unlocks.GetValueOrDefault(unit);
    }

    private static readonly Regex Quoted = new("\"([^\"]{4,})\"|'([^']{4,})'", RegexOptions.Compiled);

    private static readonly Regex Reminder = new(@"\s*\([^)]*\)", RegexOptions.Compiled);

    /// <summary>
    /// Whether the refusal of a card names this printed line as text the engine does not run (a partial template bind's
    /// dropped text, or text quoted in the reason), so that a family reading the line is not enough. Any other refusal of an
    /// unproved card is taken as the work of the units of its open lines.
    /// </summary>
    internal static bool RefusalNames(string name, string reason, string dropped, string line)
    {
        // The card's own name is "~" on both sides, as the dropped texts write it; its apostrophe is no quote.
        string Own(string text) => text.Replace(name, "~", StringComparison.Ordinal);
        var printed = Own(line);
        return Quoted.Matches(Own(reason))
            .Select(m => m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value)
            .Append(dropped)
            .SelectMany(t => t.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            // A dropped text can leave words out ("\u2026"): every part it keeps is on the line. Reminder text is on no line.
            .Select(t => Reminder.Replace(t, "").Split('\u2026', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .Any(parts => parts.Length > 0 && parts.All(p => printed.Contains(p, StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>
    /// What a refused card still needs. A line is open unless its record proves it or a family's proof would claim it. An
    /// open line needs the unit of every row on it that is not family proved; a row "proved (own test)" on another card
    /// proves nothing here, and its unit is no unit of the list. An open line whose rows are all family proved has no unit
    /// that would prove it: the card is held.
    /// </summary>
    internal static Card Of(string name, bool needsDefinition, bool held, IEnumerable<Line> lines,
        IReadOnlySet<string>? witnessed = null, bool shell = false)
    {
        var rows = new SortedSet<string>(StringComparer.Ordinal);
        var nodes = new SortedSet<string>(StringComparer.Ordinal);
        var missing = new SortedSet<string>(StringComparer.Ordinal);
        var open = new List<Line>();
        var holds = held ? Hold.FamilyException : Hold.None;
        foreach (var line in lines)
        {
            if (line.Proved || (line.Read && !shell && !line.FamilyException)) continue;
            var lineHasUnit = false;
            var lineHasPart = false;
            var openRows = new List<LineRow>(line.Rows.Count);
            foreach (var row in line.Rows)
            {
                IReadOnlyList<string> unknown = [];
                if (!line.Read && !row.FamilyProved)
                {
                    lineHasUnit = true;
                    rows.Add(row.Unit);
                    nodes.UnionWith(row.Nodes);
                    unknown = witnessed is null ? row.Nodes : [.. row.Nodes.Where(n => !witnessed.Contains(n))];
                    missing.UnionWith(unknown);
                    lineHasPart |= unknown.Count > 0;
                }
                openRows.Add(row with { Nodes = unknown });
            }
            if (!line.Read && !lineHasUnit) holds |= Hold.NoProofUnit;
            open.Add(line with { Rows = openRows, NamesUnbuiltText = (line.Read && shell) || (line.NamesUnbuiltText && !lineHasPart) });
        }
        return new Card(name, needsDefinition, [.. rows], [.. nodes])
        {
            Holds = holds, OpenLines = open, Missing = [.. missing], NeedsWiring = open.Exists(l => l.NamesUnbuiltText),
        };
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
