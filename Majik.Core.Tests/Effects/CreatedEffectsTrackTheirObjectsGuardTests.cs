using System.Text.RegularExpressions;
using FluentAssertions;
using Xunit;

namespace Majik.Core.Tests.Effects;

/// <summary>
/// #3928 — CR 400.7 / 611.2c: an effect a resolving spell or ability creates
/// for particular objects applies to them as the objects they are; a zone
/// change makes a new object it does not apply to. The layer service enforces
/// this centrally (<c>ContinuousEffect.IsLive</c>, <c>TrackedObjectGone</c>)
/// for the objects each class declares with <c>Tracks</c> /
/// <c>TracksNextBattlefieldIncarnation</c>. Every direct
/// <c>ContinuousEffect</c> subclass declares what it tracks, or is listed here
/// with why it tracks nothing. (<c>StaticAbilityEffect</c> subclasses follow
/// their source instead, CR 611.3; those with an "until end of turn" option
/// track their object when created that way.)
/// </summary>
[Trait("Category", "Guard")]
public sealed class CreatedEffectsTrackTheirObjectsGuardTests
{
    private static readonly Dictionary<string, string> TracksNothing = new()
    {
        ["StaticAbilityEffect"] = "the base of static abilities' effects (CR 611.3), which follow their source",
        ["AshiokSearchRestrictionEffect"] = "applies to players, not to an object",
    };

    private static readonly Regex Subclass = new(@"class\s+(\w+)\s*(?:\([^)]*\))?\s*:\s*ContinuousEffect\b");
    private static readonly Regex NextClass = new(@"\n\s*(?:public |internal |private |file )?(?:sealed |abstract |static )*class\s");

    [Fact]
    public void EveryCreatedEffect_DeclaresTheObjectsItTracks()
    {
        var root = RepoRoot();
        var untracked = new List<string>();
        foreach (var path in Directory.EnumerateFiles(Path.Combine(root, "Majik.Core"), "*.cs", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(root, path).Replace('\\', '/');
            if (rel.Contains("/obj/") || rel.Contains("/bin/")) continue;
            untracked.AddRange(Untracked(File.ReadAllText(path)));
        }

        // The listed classes are the engine's own, so this also fails when the scan no longer reaches the code.
        untracked.Should().BeEquivalentTo(TracksNothing.Keys,
            "a created effect declares the objects it applies to (CR 400.7, 611.2c), or is listed with why it tracks none");
    }

    /// <summary>The scan proves itself, so it needs no count of the classes, which fall as factories become data.</summary>
    [Fact]
    public void TheScan_TellsATrackedEffectFromAnUntrackedOne()
    {
        const string planted = """
            public sealed class Forgets(Permanent target) : ContinuousEffect
            {
                public override Layer Layer => Layer.Type;
            }

            internal sealed class Remembers : ContinuousEffect
            {
                public Remembers(Permanent target) => Tracks(target);
            }

            public sealed class FollowsItsSource : StaticAbilityEffect
            {
            }

            public class ForgetsToo : ContinuousEffect
            {
            }
            """;
        Untracked(planted).Should().Equal("Forgets", "ForgetsToo");
    }

    private static IEnumerable<string> Untracked(string text)
    {
        foreach (Match m in Subclass.Matches(text))
        {
            var rest = text[m.Index..];
            var next = NextClass.Match(rest, m.Length);
            var body = next.Success ? rest[..next.Index] : rest;
            if (!body.Contains("Tracks(") && !body.Contains("TracksNextBattlefieldIncarnation("))
                yield return m.Groups[1].Value;
        }
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Majik.sln"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Majik.sln not found above the test output");
    }
}
