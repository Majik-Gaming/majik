using Majik.Core.CardData;
using Majik.TestSupport;
using Xunit;

// With the other whole-card games; CI runs this class as a shard of its own (scripts/ci-shards.json).
namespace Majik.Core.Api.Tests.WholeCards;

/// <summary>
/// Each card the definition generator released (the rows of the files in <c>released-cards/</c>), every printed line played on
/// the card itself in games of four seats; <see cref="WholeCardInAGame"/> plays each at two.
/// The release cohort also includes changed cards that can be played whole without a generator release row.
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("NotAGuard", "plays each released card once, in api-tests")]
public sealed class ReleasedCardsAtFourSeatsInAGameTests
{
    private const string Folder = "Majik.Core.Api.Tests/Definitions/released-cards";

    internal static IEnumerable<string> Names => Ratchet.Working.Files(Folder)
        .SelectMany(path => Ratchet.Rows(Ratchet.Working.Read(path))).Select(row => row[0]);

    public static TheoryData<string> Cards() => CardFilter.IsReleaseCheck
        ? [.. Names.Concat(WholeCards.Cards).Distinct(StringComparer.Ordinal)]
        : [.. Names];

    [SlicedTheory(CardRows = true)]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    // Some line games declare what the rules refuse: WholeCards.Play fails on any other contained fault.
    [ExpectsContainedFault]
    public Task EveryPrintedLineDoesWhatItSaysAtFourSeats(string name)
    {
        Assert.True(CardImplementation.IsPlayable(name, out var refusal), refusal);
        return WholeCards.PlayAtFourSeats(name);
    }
}
