using Majik.TestSupport;
using Xunit;

// With the other whole-card games, so that one CI leg builds what they share.
namespace Majik.Core.Api.Tests.WholeCards;

/// <summary>
/// Each card the definition generator released (the rows of the files in <c>released-cards/</c>), every printed line played on
/// the card itself in games of four seats; <see cref="WholeCardInAGame"/> plays each at two.
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("NotAGuard", "plays each released card once, in api-tests")]
[OwnCardRows("four seats for each released card")]
public sealed class ReleasedCardsAtFourSeatsInAGameTests
{
    private const string Folder = "Majik.Core.Api.Tests/Definitions/released-cards";

    public static TheoryData<string> Cards() => [.. Ratchet.Working.Files(Folder)
        .SelectMany(path => Ratchet.Rows(Ratchet.Working.Read(path))).Select(row => row[0])];

    [SlicedTheory(CardRows = true)]
    [MemberData(nameof(Cards))]
    // Some line games declare what the rules refuse: WholeCards.Play fails on any other contained fault.
    [ExpectsContainedFault]
    public Task EveryPrintedLineDoesWhatItSaysAtFourSeats(string name) => WholeCards.PlayAtFourSeats(name);
}
