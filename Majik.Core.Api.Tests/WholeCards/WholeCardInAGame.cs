using FluentAssertions;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.WholeCards;

/// <summary>Every printed line of each card the families ask to be played whole, on the real card in a real game
/// (CR 113.1; owner: a card is playable only when all of its abilities work).</summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("NotAGuard", "plays each card once, in api-tests; WholeCardListGuardTests is the guard on which cards are played")]
public sealed class WholeCardInAGame(ITestOutputHelper output)
{
    public static TheoryData<string> Cards() => [.. WholeCards.Cards];

    [SlicedTheory(CardRows = true)]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    // Some line games declare what the rules refuse: WholeCards.Play fails on any other contained fault.
    [ExpectsContainedFault]
    [Trait("ReleaseCohortFiltered", "check")]
    public async Task EveryPrintedLineDoesWhatItSays(string name)
    {
        var played = await WholeCards.Play(name);
        output.WriteLine($"{name}: {played.ByFamily} line(s) played by their families, {played.ByOwnTest} proved by the card's own test");
    }

    [Fact]
    public void TheCardsAreNotNone() => WholeCards.Cards.Should().HaveCountGreaterThan(2000);
}
