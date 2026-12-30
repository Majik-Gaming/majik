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

    [Fact]
    public void HandWrittenCardsTheGeneratorCanWrite_CanOnlyBeRemoved()
    {
        if (Ratchet.Base is not { } baseline) return;
        // The compiled attributes, so that a name assembled from constants is seen.
        var now = Count(WritableLegacyRows().Select(row => row.Name));
        if (now.Count == 0) return;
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
    [InlineData("Zz Fixture Guardian", "1", "Flying", true)]
    [InlineData("Zz Fixture Guardian", "*", "Flying", false)]
    [InlineData("Zz Fixture Guardian", "1", "Draw a card.", false)]
    [InlineData("Card Name", "1", "Flying", false)]
    public void AReplacement_StillHasToPassTheGeneratorChecks(string name, string power, string text, bool writable) =>
        DefinitionGenerator.CanGenerateReplacing(new CardEntity
        {
            Name = name, TypeLine = "Creature — Bird", OracleText = text, ManaCost = "{W}",
            Power = power, Toughness = "1", Layout = "normal",
        }).Should().Be(writable);

    // The text is planted: which old factories print readable text changes, and there will be none.
    [Fact]
    public void ARegisteredName_DoesNotHideAReplacementTheGeneratorCanWrite()
    {
        if (GeneratedCardInventory.RegisteredNames().FirstOrDefault(name => !GeneratedCardInventory.Contains(name)) is not { } registered) return;
        var row = new CardEntity
        {
            Name = registered, TypeLine = "Creature — Bird", OracleText = "Flying", ManaCost = "{W}", Power = "1", Toughness = "1", Layout = "normal",
        };
        DefinitionGenerator.Generate(row).Refusals.Should().Contain("it already has a factory or a hand-written definition");
        DefinitionGenerator.CanGenerateReplacing(row).Should().BeTrue();
    }

    private static IEnumerable<CardEntity> WritableLegacyRows() =>
        GeneratedCardInventory.HandWrittenTypes.SelectMany(type => type.GetCustomAttributes<CardNameAttribute>(inherit: false))
            .SelectMany(attribute => EmbeddedCardRepository.Shared.GetByName(attribute.Name) is { } row
                && row.Name == attribute.Name && !GeneratedCardInventory.Contains(row.Name)
                && DefinitionGenerator.CanGenerateReplacing(row) ? new[] { row } : []);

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
