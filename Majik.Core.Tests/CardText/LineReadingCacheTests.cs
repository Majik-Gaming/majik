using System.Text.RegularExpressions;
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

    [Theory]
    [InlineData("Flying (This creature can't be blocked except by creatures with flying or reach.)")]
    [InlineData("  Flying  ")]
    public void ALineIsReadWithoutItsReminderTextOnceInsideAScope(string line)
    {
        var outside = LineText.Bare(line);
        using var cache = LineReadingCache.Enter();
        Assert.Equal(outside, LineText.Bare(line));
        Assert.Same(LineText.Bare(line), LineText.Bare(line));
    }

    // "this <noun>" is marked at word boundaries only (CR 201.5).
    [Theory]
    [InlineData("This creature gets +1/+1.", "~ gets +1/+1.")]
    [InlineData("Sacrifice this bird: this permanent's controller gains 1 life.", "Sacrifice ~: ~'s controller gains 1 life.")]
    [InlineData("Athis creature, this creatures, this creature_, this creatureling.", "Athis creature, this creatures, this creature_, this creatureling.")]
    [InlineData("Exile this this creature", "Exile this ~")]
    public void ThisAndOneOfTheCardsNounsIsItsOwnMark(string line, string marked) =>
        Assert.Equal(marked, SelfReference.Normalise(line, Card()));

    [Fact]
    public void AWordEndsWhereAPatternsWordBoundaryIs()
    {
        var boundary = new Regex(@"\bthis", RegexOptions.CultureInvariant);
        Assert.Empty(Enumerable.Range(0, char.MaxValue + 1).Select(i => (char)i)
            .Where(c => SelfReference.IsWordCharacter(c) == boundary.IsMatch(c + "this")).Select(c => ((int)c).ToString("X4")));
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
