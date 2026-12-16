using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests;

/// <summary>
/// #6467 — a priority's offer and a cast beside many identical
/// paid tap filters: a cost one mana too dear is refused with nothing tapped,
/// and one the board makes is offered and paid, within a bound on search
/// states (CR 601.2g-h, 605.3a).
/// </summary>
public sealed class PaidFilterGroupInAGameTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData("Darkwater Catacombs", 50)]
    [InlineData("Darkwater Catacombs", 100)]
    [InlineData("Dimir Signet", 100)]
    public async Task InAGame_ManyIdenticalFilters_OfferAndPayTheSpell(string filter, int count)
    {
        using var game = new TestGame();
        var sources = Board(game, filter, count);
        var tooDear = InHand(game, new Artifact("Too dear", $"{{{count + 2}}}"));
        var payable = InHand(game, new Artifact("Payable", $"{{{count + 1}}}"));

        ManaPaymentResolver.ResetSearchStates();
        var legal = PriorityLegalActions.Build(game.Context(game.Alice), game.Services.Effects);

        output.WriteLine($"offer: {ManaPaymentResolver.OrderedSearchStatesTotal} ordered");
        Assert.Contains(payable.InstanceId, legal.CastableCardIds);
        Assert.DoesNotContain(tooDear.InstanceId, legal.CastableCardIds);
        Assert.InRange(ManaPaymentResolver.OrderedSearchStatesTotal, 1, 3 * count);

        Assert.False(await game.CastAsync(game.Alice, tooDear));
        Assert.Equal(ZoneType.Hand, tooDear.Zone);
        Assert.All(sources, source => Assert.False(source.IsTapped));
        Assert.Empty(game.Alice.ManaPool.Units);

        Assert.True(await game.CastAsync(game.Alice, payable));
        Assert.All(sources, source => Assert.True(source.IsTapped));
        Assert.Empty(game.Alice.ManaPool.Units);
    }

    /// <summary>One Wastes and <paramref name="count"/> filters, on their
    /// controller's main phase.</summary>
    private static List<Permanent> Board(TestGame game, string filter, int count)
    {
        var sources = Enumerable.Repeat(filter, count).Prepend("Wastes")
            .Select(name => (Permanent)game.Place(game.Alice, name)).ToList();
        game.SetTurn(game.Alice);
        return sources;
    }

    private static Card InHand(TestGame game, Card card)
    {
        card.SetController(game.Alice);
        return game.Place(game.Alice, card, ZoneType.Hand);
    }
}
