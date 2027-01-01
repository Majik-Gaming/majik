using Majik.Core.CardText;
using Xunit;

namespace Majik.Core.Tests.CardText;

/// <summary>Two readings are one when they say the same, whatever card their line was found on (CR 201.2a).</summary>
public sealed class LineReadingEqualityTests
{
    private static readonly LineReading Words = new("triggered", "When ~ enters^ draw a card.", "Zz Sentinel");

    [Fact]
    public void TheNameOfTheCardALineWasFoundOnIsKeptButNotCompared()
    {
        var first = Words with { NamedSource = "Zz Sentinel" };
        var second = Words with { NamedSource = "Zz Sentinel, Combat Medic" };

        Assert.Equal("Zz Sentinel", first.NamedCard?.Name);
        Assert.Equal("Zz Sentinel, Combat Medic", second.NamedCard?.Name);
        Assert.Null(Words.NamedCard);
        Assert.Equal(Words, first);
        Assert.Equal(first, second);
        Assert.Single(new HashSet<LineReading> { Words, first, second });
    }

    [Fact]
    public void EverythingALineSaysIsCompared()
    {
        LineReading[] others =
        [
            Words with { Family = "spell" },
            Words with { Parameters = "When ~ enters^ draw two cards." },
            Words with { Self = "~" },
            Words with { Rest = "Activate only once each turn." },
            Words with { FuseFace = true },
        ];

        Assert.All(others, other => Assert.NotEqual(Words, other));
    }
}
