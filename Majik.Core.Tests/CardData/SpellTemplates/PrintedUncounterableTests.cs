using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardData.SpellTemplates;
using Majik.Core.CardText;
using Majik.Core.Game;
using Xunit;

namespace Majik.Core.Tests.CardData.SpellTemplates;

[Trait("NotAGuard", "one printed static ability and the spell it qualifies")]
public sealed class PrintedUncounterableTests
{
    [Theory]
    [InlineData("This spell can't be countered.")]
    [InlineData("This spell can’t be countered. (This includes by the ward ability.)")]
    public void AWholeParagraphIsBoundAndOnlyItsOwnTextIsRemoved(string paragraph)
    {
        var oracle = $"Destroy all creatures.\n{paragraph}\nDraw a card.";

        PrintedUncounterable.Reads(oracle).Should().BeTrue();
        PrintedUncounterable.WithoutAbility(oracle).Should().Be("Destroy all creatures.\nDraw a card.");
        var factory = new ScryfallCardFactory(EmbeddedCardRepository.Shared);
        var owner = GameBuilder.BuildDetached("Alice").Players[0];
        var card = factory.Create("Carnage Tyrant", owner);
        var entity = EmbeddedCardRepository.Shared.GetByName("Carnage Tyrant")!;
        KeywordBinder.Bind(card, entity, owner);
        var marker = card.Abilities.OfType<KeywordAbility>().Should().ContainSingle(m => m.Keyword == "Uncounterable").Which;
        marker.Source.Should().BeSameAs(card);
        marker.Controller.Should().BeSameAs(owner);
    }

    [Theory]
    [InlineData("Ward {2} (This spell can't be countered.)")]
    [InlineData("Create a token with \"This spell can't be countered.\"")]
    [InlineData("Create a token with “\nThis spell can't be countered.\n”")]
    [InlineData("If you control a Forest, this spell can't be countered.")]
    [InlineData("This spell can't be countered. Draw a card.")]
    [InlineData("The next spell you cast this turn can't be countered.")]
    [InlineData("Choose one —\n• This spell can't be countered.\n• Draw a card.")]
    [InlineData("Some other text.\nThis spell can't be countered.\n• Draw a card.")]
    [InlineData("STATION 3\nThis spell can't be countered.")]
    [InlineData("{2}: Level 2\nThis spell can't be countered.")]
    public void OtherTextIsNeverReadOrRemoved(string oracle)
    {
        PrintedUncounterable.Reads(oracle).Should().BeFalse();
        PrintedUncounterable.WithoutAbility(oracle).Should().Be(oracle);
    }

    [Fact]
    public void StrictNormalisationKeepsAnIndependentCostOrInstruction()
    {
        const string text = "Surge {U}{U}\nThis spell can't be countered.\nCounter target spell.\nYou gain 5 life.";
        PrintedUncounterable.WithoutAbility(text).Should().Contain("Surge").And.Contain("Counter target spell.");
        OracleTextNormalizer.Normalize(text).Should().Contain("Counter target spell.").And.Contain("You gain 5 life.");
    }
}
