using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.TestSupport;
using Xunit;
using static Majik.Core.Tests.CardText.WriterTestKit;

namespace Majik.Core.Tests.CardText.Families;

[Trait("NotAGuard", "unit tests of a whole-line reader and its definition output")]
public sealed class FlashKeywordWriterTests
{
    private static readonly FlashFamily Family = new();

    [Fact]
    public void FireNationAmbushers_RoundTripsThroughTheSharedKeywordWriterAndBuildsTheMarkerOnce()
    {
        var generated = Written(Pool("Fire Nation Ambushers"));
        var reading = generated.Lines.Should().ContainSingle().Subject.Reading;
        reading.Should().Be(new LineReading("flash", "this"));
        Family.Uncite(Family.Cite(reading), Pool("Fire Nation Ambushers")).Should().Be(reading);
        Family.TryRender(reading).Should().Be("Flash");
        generated.Definition.Faces[0].Abilities.Should().Equal(new AbilityDef.Keyword("Flash"));
        DefinitionSource.Write(generated).Should().Contain(".WithKeyword(\"Flash\");");

        using var game = new TestGame();
        var card = DefinitionBuild.Build(generated.Definition, game.Alice);
        card.Abilities.OfType<KeywordAbility>().Should().ContainSingle(ability => ability.Keyword == "Flash");
    }

    [Fact]
    public void ARagingKavuKeepsItsLinesInPrintedOrder_FlashThenHaste()
    {
        var generated = Written(Pool("Raging Kavu"));
        generated.Definition.Faces[0].Abilities.Should().Equal(new AbilityDef.Keyword("Flash"), new AbilityDef.Keyword("Haste"));
    }

    [Fact]
    public void TheRuleItCitesIsFlashsOwn_NotFears()
    {
        Family.Info.Rules.Should().Contain("CR 702.8a").And.NotContain(rule => rule.Contains("702.36", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("Creature", "Flash")]
    [InlineData("Artifact — Vehicle", "Flash")]
    [InlineData("Enchantment — Aura", "Flash")]
    public void ReadsTheLineOnAPermanent(string type, string text) =>
        Family.Read(new CardEntity { Name = "Bearer", TypeLine = type, OracleText = text }, text)
            .Should().Be(new LineReading("flash", "this"));

    [Theory]
    [InlineData("Creature", "flash")]
    [InlineData("Creature", "Flash.")]
    [InlineData("Creature", "Flash, haste")]
    [InlineData("Creature", "Flash {1}")]
    [InlineData("Creature", "Flashback {2}{R}")]
    [InlineData("Creature", "Creatures you control have flash.")]
    [InlineData("Instant", "Flash")]
    [InlineData("Sorcery", "Flash")]
    [InlineData("Land", "Flash")]
    [InlineData("Creature // Creature", "Flash")]
    public void RefusesTextAndCardsOutsideTheStandalonePermanentReading(string type, string text) =>
        Family.Read(new CardEntity { Name = "Bearer", TypeLine = type, OracleText = text }, text).Should().BeNull();

    [Theory]
    [InlineData("that", null, null)]
    [InlineData("this", "Bearer", null)]
    [InlineData("this", null, "x")]
    public void DefinesNothingForAReadingItDoesNotWrite(string parameters, string? self, string? rest) =>
        Family.Define(new LineReading("flash", parameters, self, rest)).Should().BeNull();
}
