using Majik.Core.CardText;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Most readings of <see cref="WatchedDeathInAGameTests"/>, in a class of their own so that CI can run them in
/// another job (<c>scripts/ci-shards.json</c>). The two classes are one collection: in one process they run one after the
/// other, because their games side by side take too much memory (<see cref="SlicedTheoryAttribute"/>). That the two play every
/// reading is held by <see cref="WatchedDeathInAGameTests.TheTwoPartsPlayEveryReadingOnce"/>.</summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[Collection(nameof(WatchedDeathInAGameTests))]
public sealed class WatchedDeathInAGameTestsSecondPart(ITestOutputHelper output)
{
    // The first class also plays every line in its tests over all of them, which takes about as long as four readings in
    // five: with one reading in five it is as long as this one.
    private const int Deal = 5;

    public static TheoryData<LineReading> ReadingsOfTheFirstPart() => Dealt(firstPart: true);

    public static TheoryData<LineReading> Readings() => Dealt(firstPart: false);

    [SlicedTheory]
    [MemberData(nameof(Readings))]
    public Task EveryReadingTriggersOnTheDeathsItsWordsName(LineReading reading) =>
        new WatchedDeathInAGameTests(output).EveryReadingTriggersOnTheDeathsItsWordsName(reading);

    /// <summary>Every <see cref="Deal"/>th reading in sorted order is the first part's, every other one this class's: a
    /// reading of a new card lands in one of them by itself.</summary>
    private static TheoryData<LineReading> Dealt(bool firstPart)
    {
        var all = new List<LineReading>();
        foreach (var reading in WatchedDeathInAGameTests.Readings()) all.Add(reading);
        var sorted = all.OrderBy(reading => reading.Parameters, StringComparer.Ordinal)
            .ThenBy(reading => reading.Self, StringComparer.Ordinal)
            .ThenBy(reading => reading.Rest, StringComparer.Ordinal);
        var data = new TheoryData<LineReading>();
        foreach (var reading in sorted.Where((_, at) => at % Deal == 0 == firstPart)) data.Add(reading);
        return data;
    }
}
