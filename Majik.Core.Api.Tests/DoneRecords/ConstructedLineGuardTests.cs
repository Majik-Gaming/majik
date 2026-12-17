using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Players.Agents;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.DoneRecords;

[Trait("Category", "Guard")]
public sealed class ConstructedLineGuardTests(ITestOutputHelper output)
{
    private const string NamedGame = "named game";

    /// <summary>The proofs whose activated lines (CR 602.1) have no typed operation to compare yet, and the item
    /// that adds it. A family that stops defining its activation, or a new one that never did, is not here and fails.
    /// A line only named games prove is not one of them: <see cref="ActivationReplay"/> finds its installation.
    /// Mana and loyalty abilities are counted below and are #6319's.</summary>
    private static readonly Dictionary<string, string> NotComparedYet = new(StringComparer.Ordinal)
    {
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
        var entries = 0;
        // #6489 — the entry replacements of the build being visited, read once for each build.
        (Majik.Core.Players.Player Seat, ILookup<Card, IReplacementEffect<ZoneMoveIntent>> Installed)? entry = null;
        var lineCounts = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var notCompared = new SortedDictionary<string, int>(StringComparer.Ordinal);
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
                problems.Add($"{row.Name} ({route}): no constructed card");
                return;
            }
            var named = new List<ReplayLine>();
            var uncheckedFaces = new HashSet<int>();
            var consumed = new HashSet<IAbility>(ReferenceEqualityComparer.Instance);
            var services = seat.Game!.Services;
            Majik.Core.Game.SpellDefinition? ResolveSpell() => SpellDefinitionResolverFactory.Create(repo, services)!
                (card, seat, services.Stack);
            if (record is not null)
                problems.AddRange(ConstructedLines.Check(declared, card, record, canonical: canonical, compared: Count,
                    consumed: consumed, resolveSpell: ResolveSpell));
            if (current is not null && !SameRecord(record, current))
                problems.AddRange(ConstructedLines.Check(declared, card, current, canonical: canonical,
                    compared: record is null ? Count : null, consumed: record is null ? consumed : null, resolveSpell: ResolveSpell));
            if (entry is not { } index || !ReferenceEquals(index.Seat, seat))
                entry = index = (seat, ConstructedEntryReplacements.Index(services.Replacements));
            var replaced = ConstructedEntryReplacements.Check(declared, card, index.Installed[card],
                unconditional: route == "generated definition");
            problems.AddRange(replaced.Problems);
            entries += replaced.Compared;
            foreach (var checkedRecord in new[] { current ?? record, current is not null && !SameRecord(record, current) ? record : null })
            {
                if (checkedRecord is null) continue;
                var first = checkedRecord == (current ?? record);
                var triggers = ConstructedTriggers.Check(declared, card, checkedRecord,
                    first ? consumed : new HashSet<IAbility>(ReferenceEqualityComparer.Instance));
                problems.AddRange(triggers.Problems);
                if (!first) continue;
                named.AddRange(triggers.Replay);
                uncheckedFaces.UnionWith(triggers.UncheckedFaces);
                foreach (var (key, count) in triggers.Compared) lineCounts[key] = lineCounts.GetValueOrDefault(key) + count;
                foreach (var (key, count) in triggers.NotCompared) notCompared[key] = notCompared.GetValueOrDefault(key) + count;
            }
            if (named.Count > 0 && replayed.All(entry => entry.Card != declared.Name))
            {
                var sites = ActivationReplay.Sites(card).ToArray();
                replayed.Add((declared.Name, route, named, sites.ToDictionary(s => s.Site, s => s.Paragraph),
                    sites.Where(s => consumed.Contains(s.Ability)).Select(s => s.Site).ToHashSet(), uncheckedFaces));
            }

            void Count(PrintedLine line, CardRecordLine claim, int compared, ReplayLine occurrence)
            {
                activations += compared;
                if (compared > 0) return;
                var kind = OracleLines.Classify(line.Text, isInstantOrSorcery: false)[0].Kind;
                if (kind is not (LineKind.Activated or LineKind.Mana or LineKind.Loyalty)) return;
                // A line only named games prove is replayed below (#6317).
                if (kind == LineKind.Activated && claim.ProvedBy.All(p => ProofName(p) == NamedGame))
                {
                    named.Add(occurrence);
                    return;
                }
                if (kind == LineKind.Activated) uncheckedFaces.Add(occurrence.Face);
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
        var replay = new ActivationReplay();
        var matched = 0;
        foreach (var (card, route, lines, sites, taken, uncheckedFaces) in replayed.OrderBy(entry => entry.Card, StringComparer.Ordinal))
        {
            var (pairs, unmatched) = replay.Match(card, lines, sites, taken, uncheckedFaces);
            matched += pairs.Count;
            problems.AddRange(unmatched.Select(problem => $"({route}) {problem}"));
        }
        output.WriteLine($"{matched} activations matched by replay of their named games, {replay.Runs} test case runs");
        foreach (var missing in complete.Except(visited).Order(StringComparer.Ordinal))
            problems.Add($"{missing} line 0: the complete record names a printing outside the current pool");

        foreach (var (kind, count) in lineCounts)
            output.WriteLine($"compared: {count} {kind}");
        output.WriteLine($"{entries} tapped-entry lines compared with their installed replacements");
        Assert.True(entries > 0, "no tapped-entry line was compared");
        output.WriteLine($"{replayed.Sum(entry => entry.Lines.Count(l => l.Triggered))} triggered lines replayed");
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
