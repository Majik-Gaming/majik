using Majik.Core.CardData;
using Majik.Core.CardText;
using Xunit;

namespace Majik.Core.Tests.CardText;

public sealed class LineReadingCacheTests
{
    private static CardEntity Card() => new() { Name = "Zz Fixture", TypeLine = "Creature — Bird", OracleText = "Flying" };

    [Fact]
    public void ACardIsCutAndMarkedOnceInsideAScopeAndAfreshOutsideOne()
    {
        var card = Card();
        const string line = "When Zz Fixture dies, draw a card.";
        Assert.NotSame(PrintedLines.Of(card), PrintedLines.Of(card));
        using (LineReadingCache.Enter())
        {
            Assert.Same(PrintedLines.Of(card), PrintedLines.Of(card));
            Assert.Same(SelfReference.Normalise(line, card), SelfReference.Normalise(line, card));
            Assert.Equal("When ~ dies, draw a card.", SelfReference.Normalise(line, card));
        }
        Assert.Null(LineReadingCache.Current);
        Assert.NotSame(PrintedLines.Of(card), PrintedLines.Of(card));
    }

    [Fact]
    public void ACardWhoseTextChangedIsCutAgain()
    {
        var card = Card();
        using var cache = LineReadingCache.Enter();
        var before = PrintedLines.Of(card);
        card.OracleText = "Reach";
        Assert.Equal("Reach", PrintedLines.Of(card)[1].Text);
        Assert.Equal("Flying", before[1].Text);
    }

    [Fact]
    public void ANestedScopeHandsBackTheOuterOne()
    {
        using var outer = LineReadingCache.Enter();
        using (LineReadingCache.Enter()) Assert.NotSame(outer, LineReadingCache.Current);
        Assert.Same(outer, LineReadingCache.Current);
    }
}
