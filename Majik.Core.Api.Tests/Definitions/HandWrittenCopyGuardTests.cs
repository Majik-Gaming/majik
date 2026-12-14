using System.Reflection;
using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.Api.Tests.Families;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.GeneratedDefinitions;

/// <summary>
/// #5887 — a card the generator can write (every rules line has a definition form, #4625) is not written by hand: no
/// new factory and no new hand-written definition for it. The ones on main can only be removed.
/// </summary>
[Trait("Category", "Guard")]
public sealed class HandWrittenCopyGuardTests
{
    private const string RatchetName = "hand-written-copies-of-generated-cards";

    private static readonly Lazy<IReadOnlyList<WholeLineFamily>> Families = new(() =>
        [.. NodeFamilyRegistry.Discover(typeof(WholeLineFamily).Assembly).OfType<WholeLineFamily>()]);

    private static bool Writable(CardEntity row) =>
        row.Layout == "normal" && row.Faces.Count == 0 && !row.TypeLine.Contains("//", StringComparison.Ordinal)
        && PrintedLines.Of(row).Where(line => line.Number > 0).All(line =>
            Families.Value.Any(f => f.Read(row, line.RecordText) is { } reading && f.Define(reading) is { Count: > 0 }));

    [Fact]
    public void HandWrittenCardsTheGeneratorCanWrite_CanOnlyBeRemoved()
    {
        if (Ratchet.Base is not { } baseline) return;
        // The compiled attributes, so that a name assembled from constants is seen.
        var now = Count(typeof(CardNameAttribute).Assembly.GetTypes()
            .Where(type => type.Namespace != DefinitionGenerator.GeneratedNamespace)
            .SelectMany(type => type.GetCustomAttributes<CardNameAttribute>(inherit: false))
            .Select(a => a.Name)
            .Where(name => EmbeddedCardRepository.Shared.GetByName(name) is { } row && row.Name == name && Writable(row)));
        now.Should().NotBeEmpty("a guard over no card proves nothing");
        var names = string.Join('|', now.Keys.Order(StringComparer.Ordinal).Select(Regex.Escape));
        var previous = Count(baseline.MatchingFiles("Majik.Core", $"\"({names})\"")
            .Where(path => path.EndsWith(".cs", StringComparison.Ordinal)
                && !path.Contains("/Defined/Generated/", StringComparison.Ordinal))
            .SelectMany(path => EntersGainLifeFactoryGuardTests.SourceNames(baseline.Read(path)!))
            .Where(now.ContainsKey));

        Ratchet.Compare(RatchetName, now, previous, [])
            .Should().BeEmpty("run `generate-definitions --card <name>` instead (Majik-Gaming/majik#4625)");
    }

    [Theory]
    [InlineData("Flying", true)]
    [InlineData("First strike, haste", true)]
    [InlineData("", true)]
    [InlineData("Flying, protection from red", false)]
    [InlineData("Draw a card.", false)]
    public void TheGeneratorCanWrite_OnlyACardWhoseEveryLineHasADefinitionForm(string text, bool writable) =>
        Writable(new CardEntity
        {
            Name = "Zz Fixture Guardian", TypeLine = "Creature — Bird", OracleText = text, ManaCost = "{W}",
            Power = "1", Toughness = "1", Layout = "normal",
        }).Should().Be(writable);

    [Fact]
    public void ANewHandWrittenCopy_IsNamedByTheRatchet() =>
        Ratchet.Compare(RatchetName,
                Count(EntersGainLifeFactoryGuardTests.SourceNames(
                    """[CardName(CardName)] class Maiden { const string CardName = "Bird Maiden"; }""")),
                new Dictionary<string, int>(), [])
            .Should().ContainSingle().Which.Should().Contain("Bird Maiden");

    private static IReadOnlyDictionary<string, int> Count(IEnumerable<string> names) =>
        names.GroupBy(name => name, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.Count(), StringComparer.Ordinal);
}
