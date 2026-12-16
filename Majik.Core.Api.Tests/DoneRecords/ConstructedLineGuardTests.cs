using System.Diagnostics;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.DoneRecords;

[Trait("Category", "Guard")]
public sealed class ConstructedLineGuardTests(ITestOutputHelper output)
{
    [Fact]
    public void EveryCompleteRecordHasItsPrintedActivationsInTheNamedDeckBuild()
    {
        var total = Stopwatch.StartNew();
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
        long ticks = 0, bytes = 0;
        var preparation = total.Elapsed;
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
            var start = Stopwatch.GetTimestamp();
            var allocated = GC.GetAllocatedBytesForCurrentThread();
            if (record is not null)
                problems.AddRange(ConstructedLines.Check(declared, card, record, canonical: canonical, count: n => activations += n));
            if (current is not null && !SameRecord(record, current))
                problems.AddRange(ConstructedLines.Check(declared, card, current, canonical: canonical, count: record is null ? n => activations += n : null));
            ticks += Stopwatch.GetTimestamp() - start;
            bytes += GC.GetAllocatedBytesForCurrentThread() - allocated;
        });
        foreach (var missing in complete.Except(visited).Order(StringComparer.Ordinal))
            problems.Add($"{missing} line 0: the complete record names a printing outside the current pool");

        output.WriteLine($"{pool.Count} pool rows, {rows.Length} complete builds, {activations} checked activations");
        foreach (var (route, count) in routes.OrderBy(entry => entry.Key, StringComparer.Ordinal))
            output.WriteLine($"{route}: {count}");
        output.WriteLine($"Claims/pool setup: {preparation.TotalMilliseconds:F1} ms. Comparison: " +
            $"{Stopwatch.GetElapsedTime(0, ticks).TotalMilliseconds:F1} ms, {bytes:N0} B. Total: {total.Elapsed.TotalMilliseconds:F1} ms.");
        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems.Distinct()));
    }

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
