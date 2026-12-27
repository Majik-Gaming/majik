using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Decisions;
using Majik.Core.Game;
using Majik.Core.Mana;
using Majik.Core.Payments;
using Majik.Core.Players.Agents;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests;

/// <summary>
/// #5808 — a priority's offer beside a Signet and fourteen non-basic lands: a
/// cost one mana too dear is refused and one the board makes is offered and
/// cast, within a bound on search states (CR 601.2g). The plain lands are
/// decided once, not as every subset of the tapped ones.
/// </summary>
public sealed class PlainSourceManaOfferTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(null)]
    [InlineData(0)]
    [ExpectsContainedFault]
    public async Task AFilterSupportsAutoPayUntilTheOrderedSearchLimitIsReached(int? stateLimit)
    {
        using var game = new TestGame(orderedManaSearchStateLimit: stateLimit);
        using var diagnostics = EngineDiagnostics.Collect();
        var forest = (Permanent)game.Place(game.Alice, "Forest");
        var filter = (Permanent)game.Place(game.Alice, "Unknown Shores");
        game.SetTurn(game.Alice);
        var spell = InHand(game, new Artifact("Filtered spell", "{U}"));
        var cost = TotalCost.OfMana(ManaCost.Parse("{U}"), ManaSpendContext.None);
        var payment = PaymentContext.For(game.Alice);

        var offer = PriorityLegalActions.Build(game.Context(game.Alice), game.Services.Effects);
        if (stateLimit is null)
        {
            Assert.Contains(spell.InstanceId, offer.CastableCardIds);
            Assert.NotNull(Payment.Propose(cost, payment));
            Assert.True(await game.CastAsync(game.Alice, spell));
            Assert.True(forest.IsTapped);
            Assert.True(filter.IsTapped);
            Assert.Empty(diagnostics.Faults);
            return;
        }

        Assert.DoesNotContain(spell.InstanceId, offer.CastableCardIds);
        Assert.Null(Payment.Propose(cost, payment));
        game.Services.Decisions.Seat(game.Alice, new AgentDecider(new ScriptedAgent()), SeatKind.Remote);

        var humanOffer = PriorityLegalActions.Build(game.Context(game.Alice), game.Services.Effects);
        Assert.Contains(spell.InstanceId, humanOffer.CastableCardIds);
        var request = new PaymentRequest(cost, payment, spell);
        Assert.False(request.AutoPayAvailable);
        Assert.Contains("Choose mana abilities", request.Options.AutoPayUnavailable!.Text);
        Assert.False(forest.IsTapped);
        Assert.False(filter.IsTapped);
        Assert.StartsWith("Ordered mana search limit", Assert.Single(diagnostics.Faults).Context);
    }

    /// <summary>The ten original duals and four shocklands.</summary>
    private static readonly string[] FourteenLands =
    [
        "Tundra", "Underground Sea", "Badlands", "Taiga", "Savannah", "Scrubland", "Volcanic Island", "Bayou",
        "Plateau", "Tropical Island", "Hallowed Fountain", "Watery Grave", "Blood Crypt", "Stomping Ground",
    ];

    [Fact]
    public async Task InAGame_ASignetAndFourteenLands_OfferAndPayTheSpell()
    {
        using var game = new TestGame();
        var sources = new[] { "Dimir Signet" }.Concat(FourteenLands)
            .Select(name => (Permanent)game.Place(game.Alice, name)).ToList();
        game.SetTurn(game.Alice);
        var tooDear = InHand(game, new Artifact("Too dear", "{14}{U}{B}"));
        var payable = InHand(game, new Artifact("Payable", "{13}{U}{B}"));

        ManaPaymentResolver.ResetSearchStates();
        var legal = PriorityLegalActions.Build(game.Context(game.Alice), game.Services.Effects);
        var states = ManaPaymentResolver.SearchStatesTotal;

        output.WriteLine($"offer: {states} states, {ManaPaymentResolver.OrderedSearchStatesTotal} ordered");
        Assert.Contains(payable.InstanceId, legal.CastableCardIds);
        Assert.DoesNotContain(tooDear.InstanceId, legal.CastableCardIds);
        Assert.InRange(states, 1, 5_000);
        Assert.True(await game.CastAsync(game.Alice, payable));
        Assert.All(sources, source => Assert.True(source.IsTapped));
    }

    // #5862 — the same beside painlands and Mana Confluence, which cost damage
    // and life: they too are decided once.
    [Fact]
    public async Task InAGame_ASignetBesidePainlandsAndConfluences_OffersAndPaysTheSpell()
    {
        using var game = new TestGame();
        var sources = new[]
            {
                "Dimir Signet", "Underground River", "Shivan Reef", "Adarkar Wastes", "Yavimaya Coast",
                "Karplusan Forest", "Caves of Koilos", "Mana Confluence", "Mana Confluence", "Mana Confluence",
            }
            .Select(name => (Permanent)game.Place(game.Alice, name)).ToList();
        game.SetTurn(game.Alice);
        var tooDear = InHand(game, new Artifact("Too dear", "{9}{U}{B}"));
        var payable = InHand(game, new Artifact("Payable", "{8}{U}{B}"));

        ManaPaymentResolver.ResetSearchStates();
        var legal = PriorityLegalActions.Build(game.Context(game.Alice), game.Services.Effects);
        var states = ManaPaymentResolver.SearchStatesTotal;

        output.WriteLine($"offer: {states} states, {ManaPaymentResolver.OrderedSearchStatesTotal} ordered");
        Assert.Contains(payable.InstanceId, legal.CastableCardIds);
        Assert.DoesNotContain(tooDear.InstanceId, legal.CastableCardIds);
        Assert.InRange(states, 1, 10_000);
        Assert.True(await game.CastAsync(game.Alice, payable));
        Assert.All(sources, source => Assert.True(source.IsTapped));
    }

    // #5903 — after Channel resolves, its life payment is one more way to make
    // mana: the painlands are still decided once, and a spell no payment makes
    // is refused within the bound (CR 119.4, 120.3, 605.3a).
    [Fact]
    public async Task InAGame_AfterChannelResolves_OffersAndPaysWithinTheBound()
    {
        using var game = new TestGame(format: Rules.GameFormat.Vintage);
        var sources = new[]
            {
                "Dimir Signet", "Underground River", "Shivan Reef", "Adarkar Wastes", "Yavimaya Coast",
                "Karplusan Forest", "Caves of Koilos",
            }
            .Select(name => (Permanent)game.Place(game.Alice, name)).ToList();
        game.SetTurn(game.Alice);
        var channel = game.Place(game.Alice, "Channel", ZoneType.Hand);
        game.AddMana(game.Alice, "GG");
        Assert.True(await game.CastAsync(game.Alice, channel));
        await game.ResolveAsync();
        var tooDear = InHand(game, new Artifact("Too dear", "{30}{U}{B}"));
        var payable = InHand(game, new Artifact("Payable", "{16}{U}{B}"));

        ManaPaymentResolver.ResetSearchStates();
        var legal = PriorityLegalActions.Build(game.Context(game.Alice), game.Services.Effects);
        var states = ManaPaymentResolver.SearchStatesTotal;

        output.WriteLine($"offer: {states} states, {ManaPaymentResolver.OrderedSearchStatesTotal} ordered");
        Assert.Contains(payable.InstanceId, legal.CastableCardIds);
        Assert.DoesNotContain(tooDear.InstanceId, legal.CastableCardIds);
        Assert.InRange(states, 1, 5_000);
        Assert.Equal(20, game.Alice.LifeTotal);
        Assert.True(await game.CastAsync(game.Alice, payable));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, payable.Zone);
        Assert.All(sources, source => Assert.True(source.IsTapped));
        Assert.True(game.Alice.LifeTotal < 12, "Channel paid for what the permanents could not");
    }

    /// <summary>The prompt's list asks, for each source searched in order, for
    /// one payment that uses it. Any payment will do, so the plain lands are
    /// tried with the most mana first: no search through every start too small
    /// to pay (6,480 states before, for the board of
    /// <c>ManaPromptSourcesGuardTests.BuildingTheList_IsCheap</c>).</summary>
    [Fact]
    public void ThePromptsList_BesideTreasuresAndSpawns_IsBuiltWithinTheBound()
    {
        var t = DeckCardBehaviour.LiveTable.Create(new DeckCardBehaviour.Seat(Battlefield:
        [
            "Forest", "Forest", "Forest", "Swamp", "Swamp", "Swamp", "Mountain", "Mountain", "Island", "Island", "Plains", "Plains",
        ]), new DeckCardBehaviour.Seat());
        for (var i = 0; i < 3; i++)
        {
            foreach (var token in new ICard[] { Tokens.TokenFactory.CreateTreasure(t.Alice), Tokens.TokenFactory.CreateEldraziSpawn(t.Alice) })
                if (token.Zone != ZoneType.Battlefield) t.PlaceBuilt(t.Alice, token);
        }
        var resolver = new ManaPaymentResolver(t.Facade.ContinuousEffects);

        ManaPaymentResolver.ResetSearchStates();
        var listed = resolver.OptionsFor(t.Alice, ValueObjects.ManaCost.Parse("{4}{B}{B}{G}"), Mana.ManaSpendContext.None,
            exclude: null, autoAvailable: false).Sources;

        output.WriteLine($"list: {ManaPaymentResolver.SearchStatesTotal} states, {ManaPaymentResolver.OrderedSearchStatesTotal} ordered");
        Assert.Equal(18, listed.Count);
        Assert.InRange(ManaPaymentResolver.SearchStatesTotal, 1, 2_000);
        Assert.InRange(ManaPaymentResolver.OrderedSearchStatesTotal, 0, 100);
    }

    private static Card InHand(TestGame game, Card card)
    {
        card.SetController(game.Alice);
        return game.Place(game.Alice, card, ZoneType.Hand);
    }
}
