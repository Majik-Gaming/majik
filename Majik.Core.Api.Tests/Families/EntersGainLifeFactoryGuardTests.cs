using System.Reflection;
using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
public sealed class EntersGainLifeFactoryGuardTests
{
    private const string RatchetName = "enters-gain-life-legacy-builders";
    private const string Engine = "Majik.Core";

    private static readonly Regex Registration = new(
        """\bCardName(?:Attribute)?\s*\(\s*(?:"(?<name>[^"]+)"|(?<constant>\w+))""",
        RegexOptions.CultureInvariant);

    private static readonly Regex NameConstant = new(
        """\bconst\s+string\s+(?<key>\w+)\s*=\s*"(?<name>[^"]+)";""",
        RegexOptions.CultureInvariant);

    private static readonly Lazy<HashSet<string>> Readers = new(() =>
    {
        var family = new EntersGainLifeFamily();
        return FamilyCards.PoolLines().Where(row => row.Lines.Any(l => family.Read(row.Card, l.RecordText) is not null))
            .Select(row => row.Card.Name).ToHashSet(StringComparer.Ordinal);
    });

    [Fact]
    public void LegacyBuildersForThisLine_CanOnlyBeRemoved()
    {
        if (Ratchet.Base is not { } baseline) return;
        // Use the compiled attributes for new code, including names assembled from constants.
        var now = Count(typeof(CardNameAttribute).Assembly.GetTypes()
            .Where(type => DefinitionGenerator.CardOfGenerated(type) is null)
            .SelectMany(type => type.GetCustomAttributes<CardNameAttribute>(inherit: false)
                .Select(a => (a.Name, type.Namespace?.EndsWith(".Defined", StringComparison.Ordinal) == true))));
        var cardNames = string.Join('|', Readers.Value.Order(StringComparer.Ordinal).Select(Regex.Escape));
        var previous = Count(baseline.MatchingFiles(Engine, $"\"({cardNames})\"")
            .Where(path => path.EndsWith(".cs", StringComparison.Ordinal) && !path.Contains("/Defined/Generated/", StringComparison.Ordinal))
            .SelectMany(path => SourceNames(baseline.Read(path)!)
                .Select(name => (name, path.Contains("/Defined/", StringComparison.Ordinal)))));
        Ratchet.Compare(RatchetName, now, previous, [])
            .Should().BeEmpty("new cards with this line use the shared family (Majik-Gaming/majik#5905)");
    }

    [Theory]
    [InlineData("Factories", """[CardName("Angel of Mercy")]""")]
    [InlineData("Defined", """[CardName(CardName)] class Angel { const string CardName = "Angel of Mercy"; }""")]
    public void ANewHandWrittenBuilder_IsNamedByTheRatchet(string folder, string source)
    {
        var now = Count(SourceNames(source).Select(name => (name, folder == "Defined")));
        Ratchet.Compare(RatchetName, now, new Dictionary<string, int>(), []).Should().ContainSingle()
            .Which.Should().Contain($"Angel of Mercy ({folder})");
    }

    private static IReadOnlyDictionary<string, int> Count(IEnumerable<(string Name, bool Defined)> registrations) =>
        registrations.Where(r => Readers.Value.Contains(r.Name))
            .Select(r => $"{r.Name} ({(r.Defined ? "Defined" : "Factories")})")
            .GroupBy(key => key, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.Count(), StringComparer.Ordinal);

    /// <summary>The card names a source file registers, as literals or through a constant.</summary>
    internal static IEnumerable<string> SourceNames(string source)
    {
        var registrations = Registration.Matches(source);
        if (registrations.Count == 0) yield break;
        var constants = NameConstant.Matches(source).ToLookup(m => m.Groups["key"].Value, m => m.Groups["name"].Value,
            StringComparer.Ordinal);
        foreach (Match match in registrations)
            if (match.Groups["name"] is { Success: true } literal) yield return literal.Value;
            else
                foreach (var name in constants[match.Groups["constant"].Value]) yield return name;
    }
}
