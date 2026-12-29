using Majik.TestSupport;
using System.Text.RegularExpressions;
using FluentAssertions;
using Xunit;

namespace Majik.Core.Tests.Effects;

/// <summary>
/// #3991 — the source shapes that deal damage around the one damage funnel
/// (<see cref="Majik.Core.Effects.DamageFunnel"/>), counted per file in
/// <c>Majik.Core</c> against the checked-in, shrink-only list
/// <c>Effects/damage-funnel-sites.tsv</c>. A new site fails; a listed file
/// whose count drops is trimmed by the scheduled ratchet job.
/// <list type="bullet">
///   <item><c>mark</c>: damage marked on a creature or permanent by hand
///   (<c>TakeDamage</c>, <c>MarkDamage</c>). Deal it with
///   <c>Fx.DealDamage</c> / <c>Fx.DealDamageFrom</c>.</item>
///   <item><c>life-as-damage</c>: a <c>LoseLife</c> call within three lines
///   of the word "damage". Damage to a player is dealt through the funnel;
///   a real "loses N life" stays a life loss (CR 119.3) and is listed with
///   the rest until reviewed.</item>
/// </list>
/// At run time the funnel also reports damage with no source and damage
/// marked outside it (<see cref="Majik.Core.Effects.DamageWithoutSourceEvent"/>,
/// <see cref="Majik.Core.Effects.DamageOutsideFunnelEvent"/>); a real game
/// (LiveTable) fails on either. Regenerate with
/// <c>MAJIK_UPDATE_DAMAGE_FUNNEL_SITES=1</c>.
/// </summary>
[Trait("Category", "Guard")]
public sealed class DamageFunnelScanTests
{
    private static readonly Regex Mark = new(@"\.(?:TakeDamage|MarkDamage)\(");
    // A definition can respond to combat damage with a separate life-loss instruction (CR 119.3, 120.3).
    private static readonly Regex LoseLife = new(@"(?<!\bEffectDef)\.LoseLife\(");
    private static readonly Regex DamageWord = new(@"damage", RegexOptions.IgnoreCase);
    // Only the generated draw selector is unrelated to damage. Keep other uses of the enum and the rest of the line.
    private static readonly Regex DrawGroup = new(@"\bnew Drawers\.Each\(DamagedPlayers\.(?:Each|Opponents)\)");

    [Theory]
    [InlineData("new Drawers.Each(DamagedPlayers.Each)", false)]
    [InlineData("new Drawers.Each(DamagedPlayers.Opponents)", false)]
    [InlineData("new Drawers.Each(DamagedPlayers.Each), damage", true)]
    [InlineData("new EffectDef.DealDamage(DamagedPlayers.Each, amount)", true)]
    [InlineData("foreach (var player in damagedPlayers)", true)]
    [InlineData("var amount = DamagedPlayersCount();", true)]
    [InlineData("var group = DamagedPlayers.Opponents;", true)]
    public void OnlyTheDrawGroupIsIgnored(string code, bool damage) =>
        MentionsDamage(code).Should().Be(damage);

    [Theory]
    [InlineData("new EffectDef.LoseLife(LifeLosers.You, amount)", false)]
    [InlineData("player.LoseLife(amount)", true)]
    public void SeparatesAnExecutableLifeLossCallFromADefinition(string code, bool call) =>
        LoseLife.IsMatch(code).Should().Be(call);

    private static bool MentionsDamage(string line) => DamageWord.IsMatch(DrawGroup.Replace(line, ""));

    private static readonly HashSet<string> Funnel = new(StringComparer.Ordinal)
    {
        "Effects/DamageFunnel.cs", "Cards/Creature.cs", "Cards/Permanent.cs", "Cards/Planeswalker.cs",
    };

    [Fact]
    [Trait("ReleaseCohort", "MAJIK_UPDATE_DAMAGE_FUNNEL_SITES")]
    public void NoNewSiteDealsDamageAroundTheFunnel()
    {
        var found = Scan();
        var listPath = Path.Combine(TestsRoot(), "Effects", "damage-funnel-sites.tsv");
        if (Environment.GetEnvironmentVariable("MAJIK_UPDATE_DAMAGE_FUNNEL_SITES") == "1")
        {
            File.WriteAllLines(listPath, new[] { "# kind\tfile\tcount (#3991; shrink-only; MAJIK_UPDATE_DAMAGE_FUNNEL_SITES=1)" }
                .Concat(found.OrderBy(kv => kv.Key.Kind, StringComparer.Ordinal).ThenBy(kv => kv.Key.File, StringComparer.Ordinal)
                    .Select(kv => $"{kv.Key.Kind}\t{kv.Key.File}\t{kv.Value}")));
        }

        var listed = File.ReadAllLines(listPath)
            .Where(l => l.Length > 0 && !l.StartsWith('#'))
            .Select(l => l.Split('\t'))
            .ToDictionary(f => (Kind: f[0], File: f[1]), f => int.Parse(f[2]));

        var unlisted = found.Where(kv => kv.Value > listed.GetValueOrDefault(kv.Key))
            .Select(kv => $"{kv.Key.Kind} {kv.Key.File} ({kv.Value})").ToList();
        unlisted.Should().BeEmpty(
            "damage is dealt through the one damage funnel (Fx.DealDamage / Fx.DealDamageFrom), so the replacement bus and the source rules see it (#3991)");
    }

    private static Dictionary<(string Kind, string File), int> Scan()
    {
        var root = CoreRoot();
        var found = new Dictionary<(string Kind, string File), int>();
        void Count(string kind, string rel) => found[(kind, rel)] = found.GetValueOrDefault((kind, rel)) + 1;

        foreach (var rel in SourceFiles(root))
        {
            if (Funnel.Contains(rel)) continue;
            var lines = File.ReadAllLines(Path.Combine(root, rel));
            for (var i = 0; i < lines.Length; i++)
            {
                var code = lines[i].TrimStart();
                if (code.StartsWith("//", StringComparison.Ordinal)) continue;
                if (Mark.IsMatch(code)) Count("mark", rel);
                if (LoseLife.IsMatch(code))
                {
                    for (var j = Math.Max(0, i - 3); j <= i; j++)
                    {
                        if (!MentionsDamage(lines[j])) continue;
                        Count("life-as-damage", rel);
                        break;
                    }
                }
            }
        }
        return found;
    }

    /// <summary>#3991 G2 — the damage event is published by the funnel only,
    /// once per damage it deals. A site that builds one itself would double it
    /// or stand in for damage the funnel did not deal.</summary>
    private static readonly Regex DamageEventBuilt = new(@"new\s+(?:Combat)?DamageDealtEvent\s*\(");

    /// <summary>Files allowed to build a damage event: the funnel, and the
    /// combat damage assigner that is already listed above as dealing damage
    /// around the funnel (mark, life-as-damage).</summary>
    private static readonly HashSet<string> MayBuildDamageEvent = new(StringComparer.Ordinal)
    {
        "Effects/DamageFunnel.cs",
    };

    [Fact]
    public void OnlyTheFunnel_PublishesADamageEvent()
    {
        var root = CoreRoot();
        var builders = SourceFiles(root)
            .Where(rel => DamageEventBuilt.IsMatch(File.ReadAllText(Path.Combine(root, rel))))
            .ToList();

        builders.Should().BeEquivalentTo(MayBuildDamageEvent,
            "the funnel publishes one DamageDealtEvent per damage it deals; no other site builds one");
    }

    private static IEnumerable<string> SourceFiles(string root) =>
        Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(root, f).Replace('\\', '/'))
            .Where(rel => !rel.StartsWith("bin/", StringComparison.Ordinal) && !rel.StartsWith("obj/", StringComparison.Ordinal))
            .OrderBy(rel => rel, StringComparer.Ordinal);

    private static string TestsRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Majik.Core.Tests.csproj")))
        {
            dir = dir.Parent;
        }
        return dir?.FullName ?? throw new InvalidOperationException("Could not locate Majik.Core.Tests project root.");
    }

    private static string CoreRoot() => Path.Combine(Directory.GetParent(TestsRoot())!.FullName, "Majik.Core");
}
