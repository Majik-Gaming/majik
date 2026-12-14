using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests;

/// <summary>
/// #5798 — a priority's offer asks whether each card in hand can be paid for. A
/// cost that the board's life or energy cannot fund is refused within a bound on
/// search states that does not grow with the subsets of the other sources
/// (CR 118.3, 119.4, 107.14).
/// </summary>
public sealed class UnpayableLifeManaOfferTests(ITestOutputHelper output)
{
    private readonly record struct Offer(IReadOnlySet<Guid> Castable, long States, long Ordered);

    private Offer Ask(TestGame game)
    {
        ManaPaymentResolver.ResetSearchStates();
        var legal = PriorityLegalActions.Build(game.Context(game.Alice), game.Services.Effects);
        var offer = new Offer(legal.CastableCardIds.ToHashSet(),
            ManaPaymentResolver.SearchStatesTotal, ManaPaymentResolver.OrderedSearchStatesTotal);
        output.WriteLine($"offer: {offer.States} states, {offer.Ordered} ordered");
        return offer;
    }

    /// <summary>B — sources × |Remainder| × (life slack + 1) × (energy slack + 1).</summary>
    private static long Bound(int sources, long remainders, int life = 0, int energy = 0) =>
        sources * remainders * (life + 1) * (energy + 1);

    private static void Place(TestGame game, string name, int count)
    {
        for (var i = 0; i < count; i++) game.Place(game.Alice, name);
    }

    // Item 3 — the largest boards the plan asks for, offered ten times over.
    [Theory]
    [InlineData(1)]
    [InlineData(8)]
    [InlineData(32)]
    public void AProgenitusWithThreeLife_IsNotOffered_WithinTheBound(int confluences)
    {
        using var game = new TestGame(new(Life: 3));
        Place(game, "Mana Confluence", confluences);
        var progenitus = game.Place(game.Alice, "Progenitus", ZoneType.Hand);

        for (var i = 0; i < 10; i++)
        {
            var offer = Ask(game);

            Assert.DoesNotContain(progenitus.InstanceId, offer.Castable);
            Assert.Equal(0, offer.Ordered);
            // {W}{W}{U}{U}{B}{B}{R}{R}{G}{G}: 3^5 remainders.
            Assert.InRange(offer.States, 0, Bound(confluences, 243, life: 3));
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(8)]
    [InlineData(32)]
    public void ATwoBlueSpell_WithOneSharedEnergy_IsNotOffered_WithinTheBound(int hubs)
    {
        using var game = new TestGame();
        Place(game, "Aether Hub", hubs);
        game.Alice.GainEnergy(1);
        var lord = game.Place(game.Alice, "Lord of Atlantis", ZoneType.Hand);

        for (var i = 0; i < 10; i++)
        {
            var offer = Ask(game);

            Assert.DoesNotContain(lord.InstanceId, offer.Castable);
            Assert.Equal(0, offer.Ordered);
            Assert.InRange(offer.States, 0, Bound(hubs, 3, energy: 1));
        }
    }

    // Item 24 — acceptance: an unpayable spell is offered nowhere and refused
    // within the bound; with the life it is offered, and the cast pays it.
    [Fact]
    public async Task OnAnOrdinaryBigBoard_TheSpellIsOfferedOnlyWithTheLifeToPayForIt()
    {
        using var game = new TestGame(new(Life: 1), carol: new());
        var confluences = Enumerable.Range(0, 2).Select(_ => (Permanent)game.Place(game.Alice, "Mana Confluence")).ToList();
        var taigas = Enumerable.Range(0, 12).Select(_ => (Permanent)game.Place(game.Alice, "Taiga")).ToList();
        var leviathan = game.Place(game.Alice, "Inkwell Leviathan", ZoneType.Hand);
        var elemental = game.Place(game.Alice, "Air Elemental", ZoneType.Hand);

        var refused = Ask(game);

        Assert.DoesNotContain(leviathan.InstanceId, refused.Castable);
        Assert.DoesNotContain(elemental.InstanceId, refused.Castable);
        Assert.Equal(0, refused.Ordered);
        // {7}{U}{U}, the dearer of the two: 8 × 3 remainders.
        Assert.InRange(refused.States, 0, 2 * Bound(14, 24, life: 1));
        Assert.False(await game.CastAsync(game.Alice, leviathan));

        game.Alice.GainLife(1);
        var offered = Ask(game);

        Assert.Contains(leviathan.InstanceId, offered.Castable);
        Assert.Contains(elemental.InstanceId, offered.Castable);
        Assert.Equal(0, offered.Ordered);

        Assert.True(await game.CastAsync(game.Alice, leviathan));

        Assert.All(confluences, c => Assert.True(c.IsTapped));
        Assert.Equal(7, taigas.Count(t => t.IsTapped));
        Assert.Equal(0, game.Alice.LifeTotal);
    }
}
