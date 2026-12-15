using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Moq;
using Xunit;

namespace Majik.Core.Api.Tests;

/// <summary>
/// #6146 — the list a seat was dealt (CR 401.2) holds each sideboard card once,
/// however many times the sideboard is populated. Each call listed the whole
/// sideboard again after the earlier calls' cards, so building the pool one card
/// at a time (<c>GameScopeTests.BuildingACard_RegistersNothing</c>) grew the list
/// quadratically in the calls, ran for about 5 minutes on a CI runner and, alone
/// in the test host, outlasted the 330 s inactivity limit of <c>--blame-hang</c>.
/// </summary>
[Trait("Category", "Guard")]
public class SideboardDealtDeckTests
{
    private static GameFacade Empty() =>
        GameFacade.Create("Alice", "Bob", Array.Empty<ICard>(), Array.Empty<ICard>());

    [Fact]
    public void PopulatingTheSideboardAgain_ListsOnlyTheNewCards()
    {
        var facade = Empty();

        facade.PopulateSideboard(facade.Alice, new List<ICard> { new Instant("Wish A", "R") });
        facade.Alice.DealtDeck.Count.Should().Be(1);

        facade.PopulateSideboard(facade.Alice, new List<ICard> { new Instant("Wish B", "R"), new Instant("Wish C", "R") });
        var dealt = facade.Alice.DealtDeck;

        dealt.Count.Should().Be(3, "each sideboard card is dealt once");
        facade.Alice.Zones.Sideboard.GetCards().Should().HaveCount(3);
        foreach (var card in facade.Alice.Zones.Sideboard.GetCards())
            dealt[dealt.IndexOf(card.InstanceId)].Id.Should().Be(card.InstanceId);
        Enumerable.Range(0, dealt.Count).Select(i => dealt[i].Id).Distinct().Should().HaveCount(3);
    }

    [Fact]
    public void ABuildOneCardAtATime_ListsEachCardOnce()
    {
        var facade = Empty();
        const int cards = 300;

        for (var i = 0; i < cards; i++)
            facade.PopulateSideboard(facade.Alice, new List<ICard> { new Instant($"Wish {i}", "R") });

        facade.Alice.DealtDeck.Count.Should().Be(cards);
        facade.Bob.DealtDeck.Count.Should().Be(0, "the other seat's list is its own");
    }

    [Fact]
    public void RepeatedShellInOneBatch_ListsOnlyTheCardsTheZoneAccepted()
    {
        using var facade = Empty();
        var first = new Instant("Wish A", "R");
        var second = new Instant("Wish A", "R");

        facade.PopulateSideboard(facade.Alice, [first, first, second]);

        facade.Alice.Zones.Sideboard.GetCards().Should().Equal(first, second);
        var dealt = facade.Alice.DealtDeck;
        Enumerable.Range(0, dealt.Count).Select(i => dealt[i].Id).Should().Equal(first.InstanceId, second.InstanceId);
    }

    [Fact]
    public void RetryingAfterABuildFails_AccountsForTheCardsAlreadyAdded()
    {
        using var facade = Empty();
        var first = new Instant("Wish A", "R");
        var second = new Instant("Wish B", "R");
        var brokenShell = new Mock<ICard>();
        brokenShell.SetupGet(card => card.Name).Throws(new InvalidOperationException("Cannot build this card."));

        var populate = () => facade.PopulateSideboard(facade.Alice, [first, brokenShell.Object]);
        populate.Should().Throw<InvalidOperationException>().WithMessage("Cannot build this card.");
        facade.Alice.DealtDeck.Count.Should().Be(1);
        facade.PopulateSideboard(facade.Alice, [first, second]);

        facade.Alice.Zones.Sideboard.GetCards().Should().Equal(first, second);
        var dealt = facade.Alice.DealtDeck;
        Enumerable.Range(0, dealt.Count).Select(i => dealt[i].Id).Should().Equal(first.InstanceId, second.InstanceId);
    }
}
