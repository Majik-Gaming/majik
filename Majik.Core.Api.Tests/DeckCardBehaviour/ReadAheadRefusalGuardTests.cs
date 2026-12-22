using FluentAssertions;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

[Trait("Category", "Guard")]
public sealed class ReadAheadRefusalGuardTests
{
    /// <summary>CR 702.155. Every route that can bring a printed read-ahead Saga in asks for the chapter
    /// (<see cref="SagaEntryRouteGuardTests"/>), so those cards are refused only while a line is unproved.
    /// Barbara Wright gives read ahead to Saga creatures too, which still come in through synchronous routes.</summary>
    [Fact]
    public void ReadAheadRefusesOnlyTheCardThatGrantsIt_AndOnlyProvedSagasBecomePlayable()
    {
        var repo = Majik.Core.CardData.EmbeddedCardRepository.Shared;
        var names = repo.Search(null, false, int.MaxValue).Where(c =>
            c.OracleText?.Contains("read ahead", StringComparison.OrdinalIgnoreCase) == true ||
            c.Print?.Faces.Any(f => f.Printed.OracleText?.Contains("read ahead", StringComparison.OrdinalIgnoreCase) == true) == true)
            .Select(c => c.Name).ToArray();
        names.Should().HaveCountGreaterThan(1).And.Contain("Barbara Wright");
        Majik.Core.CardData.UnimplementedCards.Lines.Where(p => p.Value.Issue == 4801)
            .Select(p => p.Key).Should().Equal("Barbara Wright");
        var refused = CardPlayability.RefusedIn(names, repo);
        // The printed Sagas with every line proved are the only ones a player can be offered.
        refused.Select(r => r.Name).Should().BeEquivalentTo(names.Except(["The Elder Dragon War"]));
        refused.Where(r => r.Reason.Contains("#4801")).Select(r => r.Name).Should().Equal("Barbara Wright");
    }
}
