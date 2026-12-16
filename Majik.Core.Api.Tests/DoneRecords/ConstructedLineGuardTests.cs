using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.DoneRecords;

[Trait("Category", "Guard")]
public sealed class ConstructedLineGuardTests(ITestOutputHelper output)
{
    private const string NamedGame = "named game";

    /// <summary>The proofs whose activated lines (CR 602.1) have no typed operation to compare yet, and the item
    /// that adds it. A family that stops defining its activation, or a new one that never did, is not here and fails.
    /// Mana and loyalty abilities are counted below and are #6319's.</summary>
    private static readonly Dictionary<string, string> NotComparedYet = new(StringComparer.Ordinal)
    {
        [NamedGame] = "#6317",
        ["adapt"] = "#6319",
        ["fetch-land"] = "#6319",
        ["pay-and-tap-to-surveil"] = "#6319",
        ["sacrifice-for-a-basic-land"] = "#6319",
        ["zone-ability"] = "#6319",
    };

    [Fact]
    public void EveryCompleteRecordHasItsPrintedActivationsInTheNamedDeckBuild()
    {
        var expected = DoneRecords.Expected();
        var embedded = CardRecords.All;
        var complete = embedded.Values.Concat(expected.Values)
            .Where(record => record.Lines.Count > 0 && record.Lines.All(line => line.IsProved))
            .Select(record => record.Card).ToHashSet(StringComparer.Ordinal);
        Assert.NotEmpty(complete);
        var repo = EmbeddedCardRepository.Shared;
        var pool = repo.Search(null, implementedOnly: false, limit: int.MaxValue);
        var rows = pool.Where(row => complete.Contains(row.Name)
            || row.CanonicalRow is { } canonical && complete.Contains(canonical.Name)).ToArray();
        var visited = new HashSet<string>(StringComparer.Ordinal);
        var routes = new Dictionary<string, int>(StringComparer.Ordinal);
        var problems = new List<string>();
        var activations = 0;
        var notCompared = new SortedDictionary<string, int>(StringComparer.Ordinal);
        NamedDeckBuild.Visit(rows, (row, canonical, built, _) =>
        {
            var declared = complete.Contains(row.Name) ? row : canonical;
            visited.Add(declared.Name);
            var route = ConstructedLines.Route(built, canonical);
            routes[route] = routes.GetValueOrDefault(route) + 1;
            var record = embedded.GetValueOrDefault(declared.Name);
            var current = expected.GetValueOrDefault(declared.Name);
            if (built is not Card card)
            {
                problems.Add($"{row.Name} ({route}): no constructed card");
                return;
            }
            if (record is not null)
                problems.AddRange(ConstructedLines.Check(declared, card, record, canonical: canonical, compared: Count));
            if (current is not null && !SameRecord(record, current))
                problems.AddRange(ConstructedLines.Check(declared, card, current, canonical: canonical, compared: record is null ? Count : null));

            void Count(PrintedLine line, CardRecordLine claim, int compared)
            {
                activations += compared;
                if (compared > 0) return;
                var kind = OracleLines.Classify(line.Text, isInstantOrSorcery: false)[0].Kind;
                if (kind is not (LineKind.Activated or LineKind.Mana or LineKind.Loyalty)) return;
                foreach (var proof in claim.ProvedBy.Select(ProofName).Distinct())
                {
                    if (proof == NamedGame && claim.ProvedBy.Any(p => ProofName(p) != NamedGame)) continue;
                    var key = $"{kind}, {proof}";
                    notCompared[key] = notCompared.GetValueOrDefault(key) + 1;
                    if (kind == LineKind.Activated && !NotComparedYet.ContainsKey(proof))
                        problems.Add($"{declared.Name} ({route}) line {line.Number} [{line.RecordText}] {proof}: " +
                            "the proof defines no activation to compare with the built card; give the family a Define");
                }
            }
        });
        foreach (var stale in NotComparedYet.Keys.Where(proof => !notCompared.ContainsKey($"{LineKind.Activated}, {proof}")))
            problems.Add($"{stale}: every activated line it proves is compared now; remove it from {nameof(NotComparedYet)}");
        foreach (var missing in complete.Except(visited).Order(StringComparer.Ordinal))
            problems.Add($"{missing} line 0: the complete record names a printing outside the current pool");

        output.WriteLine($"{pool.Count} pool rows, {rows.Length} complete builds, {activations} checked activations");
        foreach (var (route, count) in routes.OrderBy(entry => entry.Key, StringComparer.Ordinal))
            output.WriteLine($"{route}: {count}");
        foreach (var (proof, count) in notCompared)
            output.WriteLine($"not compared: {count} {proof}");
        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems.Distinct()));
    }

    private static string ProofName(string citation) =>
        !citation.StartsWith(CardRecords.FamilyProofPrefix, StringComparison.Ordinal) ? NamedGame
        : citation[CardRecords.FamilyProofPrefix.Length..].Split('(')[0];

    private static bool SameRecord(CardRecord? left, CardRecord right)
    {
        if (left is null || left.TextHash != right.TextHash || left.Lines.Count != right.Lines.Count) return false;
        for (var i = 0; i < left.Lines.Count; i++)
        {
            var a = left.Lines[i];
            var b = right.Lines[i];
            if (a.Line != b.Line || a.Text != b.Text || !a.ProvedBy.SequenceEqual(b.ProvedBy)) return false;
        }
        return true;
    }
}
