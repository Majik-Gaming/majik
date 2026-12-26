using FluentAssertions;
using Majik.Core.CardText;
using Majik.Core.Definitions;
using Xunit;

namespace Majik.Core.Tests.CardText;

/// <summary>The two wordings of the count of opponents attacked this turn (CR 508.6) read and print back.</summary>
public sealed class OpponentsAttackedCountWordsTests
{
    [Theory]
    [InlineData("the number of opponents you attacked this turn", 0)]
    [InlineData("1 for each opponent you attacked this turn", 1)]
    [InlineData("2 for each opponent you attacked this turn", 2)]
    public void TheWordsReadAsTheQuantity_AndPrintBack(string words, int multiplier)
    {
        var session = Grammar.Engine.Start();
        QuantityDef expected = new QuantityDef.OpponentsAttackedThisTurn();
        if (multiplier > 0) expected = new QuantityDef.Scaled(expected, multiplier);

        session.Read<QuantityDef>(NodeKind.Quantity, new Phrase(words)).Should().Be(expected);
        session.Render(NodeKind.Quantity, expected).Should().Be(words);
    }

    [Theory]
    [InlineData("the number of opponents you attacked this combat")]
    [InlineData("the number of players you attacked this turn")]
    [InlineData("1 for each opponents you attacked this turn")]
    public void OtherWordsAreNotReadAsIt(string words) =>
        Grammar.Engine.Start().Read<QuantityDef>(NodeKind.Quantity, new Phrase(words)).Should().BeNull();
}
