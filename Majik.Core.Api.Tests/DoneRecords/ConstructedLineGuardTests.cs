using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.CardText;
using Majik.Core.Effects;
using Majik.Core.Players.Agents;
using Majik.Core.Targeting;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.DoneRecords;

[Trait("Category", "Guard")]
public sealed class ConstructedLineGuardTests(ITestOutputHelper output)
{
    [Fact]
    [Trait("ReleaseCohortFiltered", "check")]
    public void EveryCompleteRecordHasItsPrintedActivationsInTheNamedDeckBuild()
    {
        var comparisons = ConstructedLineComparison.Discover();
        // CR 113.2c: the trigger comparison skips the abilities the activation comparison used up, so it runs second.
        var order = comparisons.Select(comparison => comparison.Name).ToList();
        Assert.True(order.IndexOf(typeof(ConstructedActivationComparison).FullName!)
            < order.IndexOf(typeof(ConstructedTriggerComparison).FullName!),
            "the activation comparison must run before the trigger comparison");
        var filter = CardFilter.Current;
        var repo = EmbeddedCardRepository.Shared;
        var embedded = CardRecords.All;
        var expected = filter.IsActive
            ? DoneRecords.Expected(DeckValidation.DeckValidation.Proofs(filter),
                filter.Names.Select(repo.GetByName).OfType<CardEntity>())
            : DoneRecords.Expected();
        var complete = embedded.Values.Concat(expected.Values)
            .Where(record => filter.Lists(record.Card) && record.Lines.Count > 0 && record.Lines.All(line => line.IsProved))
            .Select(record => record.Card).ToHashSet(StringComparer.Ordinal);
        if (!filter.IsActive) Assert.NotEmpty(complete);
        var pool = repo.Search(null, implementedOnly: false, limit: int.MaxValue);
        var rows = pool.Where(row => complete.Contains(row.Name)
            || row.CanonicalRow is { } canonical && complete.Contains(canonical.Name)).ToArray();
        var visited = new HashSet<string>(StringComparer.Ordinal);
        var routes = new Dictionary<string, int>(StringComparer.Ordinal);
        var report = new ConstructedLineReport();
        var replayed = new List<(string Card, string Route, List<ReplayLine> Lines,
            Dictionary<ActivationSite, FaceParagraph?> Sites, HashSet<ActivationSite> Taken, HashSet<int> UncheckedFaces)>();
        NamedDeckBuild.Visit(rows, (row, canonical, built, seat) =>
        {
            var declared = complete.Contains(row.Name) ? row : canonical;
            visited.Add(declared.Name);
            var route = ConstructedLines.Route(built, canonical);
            routes[route] = routes.GetValueOrDefault(route) + 1;
            var record = embedded.GetValueOrDefault(declared.Name);
            var current = expected.GetValueOrDefault(declared.Name);
            if (built is not Card card)
            {
                report.Problems.Add($"{row.Name} ({route}): no constructed card");
                return;
            }
            var build = new ConstructedLineBuild(declared, canonical, card, seat, route, record,
                current is not null && !SameRecord(record, current) ? current : null, report.Problems);
            foreach (var comparison in comparisons) build.Run(comparison, report);
            build.Flush(report);
            if (build.Replay.Count > 0 && replayed.All(entry => entry.Card != declared.Name))
            {
                var sites = ActivationReplay.Sites(card).ToArray();
                replayed.Add((declared.Name, route, build.Replay, sites.ToDictionary(s => s.Site, s => s.Paragraph),
                    sites.Where(s => build.Consumed.Contains(s.Ability)).Select(s => s.Site).ToHashSet(),
                    build.UncheckedFaces));
            }
        });
        foreach (var comparison in comparisons) comparison.Finish(report, wholePool: !filter.IsActive);
        var replay = new ActivationReplay();
        var matched = 0;
        foreach (var (card, route, lines, sites, taken, uncheckedFaces) in replayed.OrderBy(entry => entry.Card, StringComparer.Ordinal))
        {
            var (pairs, unmatched) = replay.Match(card, lines, sites, taken, uncheckedFaces);
            matched += pairs.Count;
            report.Problems.AddRange(unmatched.Select(problem => $"({route}) {problem}"));
        }
        output.WriteLine($"{matched} activations matched by replay of their named games, {replay.Runs} test case runs");
        foreach (var missing in complete.Except(visited).Order(StringComparer.Ordinal))
            report.Problems.Add($"{missing} line 0: the complete record names a printing outside the current pool");

        foreach (var (kind, count) in report.Compared)
            output.WriteLine($"compared: {count} {kind}");
        foreach (var summary in report.Summaries) output.WriteLine(summary);
        output.WriteLine($"{replayed.Sum(entry => entry.Lines.Count(l => l.Triggered))} triggered lines replayed");
        output.WriteLine($"{pool.Count} pool rows, {rows.Length} complete builds, {report.CheckedActivations} checked activations");
        foreach (var (route, count) in routes.OrderBy(entry => entry.Key, StringComparer.Ordinal))
            output.WriteLine($"{route}: {count}");
        foreach (var (proof, count) in report.NotCompared)
            output.WriteLine($"not compared: {count} {proof}");
        Assert.True(report.Problems.Count == 0, string.Join(Environment.NewLine, report.Problems.Distinct()));
    }

    [Fact]
    public void APrintedDamageClaimDetectsChangesToTheInstalledSpell()
    {
        var family = new TargetedDamageFamily();
        var printed = family.DefineSpell(new LineReading(family.Name, "spell;2;attacking-or-blocking-creature", "Fixture"))!;
        var installed = printed.ToSpellDefinition(card: null, "Fixture", "{W}");

        Assert.Null(ConstructedLines.SpellDifference(printed, installed));
        Assert.NotNull(ConstructedLines.SpellDifference(printed, null));
        Assert.NotNull(ConstructedLines.SpellDifference(printed, installed with
        {
            Effect = new EffectDef.Sequence(Seq.Of(printed.Effect, printed.Effect)),
        }));
        Assert.NotNull(ConstructedLines.SpellDifference(printed, installed with
        {
            Effect = new EffectDef.DealDamage(new Affected.Target(0), new QuantityDef.Fixed(3)),
        }));
        Assert.NotNull(ConstructedLines.SpellDifference(printed, installed with
        {
            TargetRequests = [TargetRequest.For(TargetSpec.CreaturePermanent, printed.Effect.Intent)],
        }));
        Assert.NotNull(ConstructedLines.SpellDifference(printed, installed with
        {
            TargetRequests = [installed.TargetRequests[0], installed.TargetRequests[0]],
        }));
    }

    /// <summary>CR 601.2c: two targets of one spell are compared in printed order, so a swapped pair is a difference.</summary>
    [Theory]
    [InlineData("Shatter the Oath")]
    [InlineData("Eriette's Whisper")]
    public void ASpellWithItsTwoTargetsSwappedIsFound(string name)
    {
        var printed = DefinitionGenerator.Generate(EmbeddedCardRepository.Shared.GetByName(name)!).Card!.Definition.Faces[0].Spell!;
        var installed = printed.ToSpellDefinition(card: null, name, "{W}");

        Assert.Equal(2, installed.TargetRequests.Count);
        Assert.Null(ConstructedLines.SpellDifference(printed, installed));
        Assert.NotNull(ConstructedLines.SpellDifference(printed, installed with
        {
            TargetRequests = [installed.TargetRequests[1], installed.TargetRequests[0]],
        }));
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
