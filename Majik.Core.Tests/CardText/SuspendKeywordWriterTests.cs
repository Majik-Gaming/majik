using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Xunit;
using static Majik.Core.Tests.CardText.WriterTestKit;

namespace Majik.Core.Tests.CardText;

public sealed class SuspendKeywordWriterTests
{
    [Fact]
    public void AncestralVisionKeepsTheAbsentCostAndWritesSuspend()
    {
        var source = DefinitionSource.Write(Written(Pool("Ancestral Vision")));

        source.Should().Contain("new SuspendDef(4, \"{U}\")")
            .And.Contain("CardDefinition.Sorcery(CardName, \"\")")
            .And.Contain("WithColorIndicator(ManaColor.Blue)");
    }

    [Theory]
    [InlineData("Suspend X—{U}")]
    [InlineData("Suspend 4—{X}{U}")]
    [InlineData("Suspend 0—{U}")]
    [InlineData("Suspend 04—{U}")]
    [InlineData("Suspend 2147483648—{U}")]
    [InlineData("Suspend 4—{T}")]
    [InlineData("Suspend 4—{U}, discard a card.")]
    [InlineData("Target card gains suspend 4—{U}.")]
    public void LegacyAndDefinitionReadersRejectPartialOrVariableCosts(string text)
    {
        SuspendOracleParser.TryParse(text).Should().BeNull();
        new SuspendKeywordFamily().Read(null, text).Should().BeNull();
    }
}
