using System.Reflection;
using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.Api.Tests.Families;
using Majik.Core.CardData;
using Majik.Core.CardData.Factories;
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
        var now = Count(typeof(CardNameAttribute).Assembly.GetTypes()
            .Where(type => type.Namespace != DefinitionGenerator.GeneratedNamespace)
            .SelectMany(type => type.GetCustomAttributes<CardNameAttribute>(inherit: false)
                .Select(attribute => (Type: type, attribute.Name)))
            .Where(registration => EmbeddedCardRepository.Shared.GetByName(registration.Name) is { } row
                && row.Name == registration.Name && DefinitionGenerator.CanGenerateReplacing(row, registration.Type))
            .Select(registration => registration.Name));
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

    [Fact]
    public void ALegacyFactory_DoesNotHideAReplacementTheGeneratorCanWrite()
    {
        // Grizzly Bears keeps its factory: the inline fallback names it (NamedCardFactory).
        var row = EmbeddedCardRepository.Shared.GetByName("Grizzly Bears")!;

        DefinitionGenerator.Generate(row).Card.Should().BeNull();
        DefinitionGenerator.CanGenerateReplacing(row, typeof(GrizzlyBearsFactory)).Should().BeTrue();
    }

    [Theory]
    [InlineData("Zz Fixture Guardian", "1", "Flying", true)]
    [InlineData("Zz Fixture Guardian", "*", "Flying", false)]
    [InlineData("Zz Fixture Guardian", "1", "Draw a card.", false)]
    [InlineData("Card Definition", "1", "Flying", false)]
    public void AReplacement_StillHasToPassTheGeneratorChecks(string name, string power, string text, bool writable) =>
        DefinitionGenerator.CanGenerateReplacing(new CardEntity
        {
            Name = name, TypeLine = "Creature — Bird", OracleText = text, ManaCost = "{W}",
            Power = power, Toughness = "1", Layout = "normal",
        }, typeof(GrizzlyBearsFactory)).Should().Be(writable);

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
