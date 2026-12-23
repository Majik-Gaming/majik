using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardText.Families;

/// <summary>CR 702.33a. The readers of a kicker line and of the entry line that asks about it.</summary>
public sealed class KickerFamilyTests
{
    private const string Cost = "Kicker {2}{G}";
    private const string Entry = "If this creature was kicked, it enters with three +1/+1 counters on it and with trample.";

    private static CardEntity Beast(string text) => new()
    {
        Name = "Zz Kicked Beast", TypeLine = "Creature — Beast", Layout = "normal",
        ManaCost = "{1}{G}", Power = "2", Toughness = "2", OracleText = text,
    };

    [Fact]
    public void TheTwoLinesAreReadAndPrintedBack()
    {
        var card = Beast($"{Cost}\n{Entry}");
        var kicker = new KickerKeywordFamily();
        var counters = new KickedEntryCountersFamily();

        kicker.TryRender(kicker.Read(card, Cost)!).Should().Be(Cost);
        counters.TryRender(counters.Read(card, Entry)!).Should().Be(Entry);
        counters.Read(card, Entry)!.Parameters.Should().Be("3;trample");
    }

    // Every family is asked for every line of the pool, so a line that is not its kind costs it nothing.
    [Fact]
    public void ALineOfAnotherKind_IsLeftWithoutAllocating()
    {
        var card = Beast("Zz {1}: Draw a card.");
        var line = PrintedLines.Of(card).Single(l => l.Number == 1);

        foreach (var family in new WholeLineFamily[] { new KickerKeywordFamily(), new KickedEntryCountersFamily() })
            AllocationMeasurement.MinimumBytes(() =>
            {
                for (var i = 0; i < 100; i++) family.Read(card, line);
            }).Should().Be(0, $"{family.Name} read a line it does not take");
    }
}
