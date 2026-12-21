using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Counters;
using Majik.Core.Payments;
using Majik.Core.Services;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class CounteredCreatureManaInAGameTests
{
    private const int IndependentGrantStateBound = 1_024;

    // CR 605.3a, 613: these effects can change hexproof, power, or ward without
    // changing the mana granted to creatures with counters.
    [Theory]
    [InlineData("Paradise Druid")]
    [InlineData("Dungrove Elder")]
    [InlineData("Innkeeper's Talent")]
    public async Task UnrelatedCharacteristicsKeepGrantPaymentsBounded(string extraPermanent)
    {
        // Check the smaller board first so a regression does not exhaust memory on the larger one.
        await AssertBoundedOfferAndCast(extraPermanent, 5, 5);
        await AssertBoundedOfferAndCast(extraPermanent, 8, 10);
        await AssertBoundedNamedTreasureCast(extraPermanent, 5, 5);
        await AssertBoundedNamedTreasureCast(extraPermanent, 8, 10);
    }

    private static async Task AssertBoundedOfferAndCast(string extraPermanent, int creatures, int lands)
    {
        using var game = new TestGame();
        var sources = await PlaceIndependentGrantSources(game, extraPermanent, creatures, lands);
        sources.Add((Permanent)game.Place(game.Alice, "Reflecting Pool"));
        var offered = GrantPaymentSpell(game, $"{{{sources.Count - 3}}}{{G}}{{G}}");
        var request = TestPayments.Request(game.Alice, offered.ManaCost, offered);

        ManaPaymentResolver.ResetSearchStates();
        var plan = Assert.IsType<PaymentPlan>(request.Proposal);
        Assert.InRange(ManaPaymentResolver.SearchStatesTotal, 1, IndependentGrantStateBound);
        Assert.Equal(sources.Count - 1, plan.Activations.Length);
        Assert.Null(request.Check(PaymentAnswer.Of(plan)));

        game.SetTurn(game.Alice);
        ManaPaymentResolver.ResetSearchStates();
        var legal = PriorityLegalActions.Build(game.Context(game.Alice), game.Services.Effects);
        Assert.Contains(offered.InstanceId, legal.CastableCardIds);
        Assert.InRange(ManaPaymentResolver.SearchStatesTotal, 1, IndependentGrantStateBound);

        var named = GrantPaymentSpell(game, $"{{{sources.Count - 2}}}{{G}}{{G}}");
        await AssertBoundedNamedCast(game, sources, named);
        Assert.All(sources, source => Assert.True(source.IsTapped));
    }

    private static async Task AssertBoundedNamedTreasureCast(string extraPermanent, int creatures, int lands)
    {
        using var game = new TestGame();
        var sources = await PlaceIndependentGrantSources(game, extraPermanent, creatures, lands);
        var treasure = TokenFactory.CreateTreasure(game.Alice, game.Services.Zones);
        sources.Add(treasure);

        // The exact total needs every named source, including the Treasure.
        var named = GrantPaymentSpell(game, $"{{{sources.Count - 2}}}{{R}}{{G}}");
        await AssertBoundedNamedCast(game, sources, named);
        Assert.All(sources.Where(source => source != treasure), source => Assert.True(source.IsTapped));
        Assert.NotEqual(ZoneType.Battlefield, treasure.Zone);
    }

    private static async Task AssertBoundedNamedCast(TestGame game, IReadOnlyList<Permanent> sources, Card spell)
    {
        var request = TestPayments.Request(game.Alice, spell.ManaCost, spell);
        ManaPaymentResolver.ResetSearchStates();
        var plan = request.PlanFrom(sources);
        Assert.InRange(ManaPaymentResolver.SearchStatesTotal, 1, IndependentGrantStateBound);
        Assert.Equal(sources.Select(source => source.Ref).ToHashSet(), plan.Activations.Select(use => use.Source).ToHashSet());
        Assert.Null(request.Check(PaymentAnswer.Of(plan)));

        game.Script(game.Alice).QueueMana(_ => PaymentAnswer.Of(plan));
        ManaPaymentResolver.ResetSearchStates();
        Assert.True(await game.CastAsync(game.Alice, spell));
        Assert.InRange(ManaPaymentResolver.SearchStatesTotal, 0, IndependentGrantStateBound);
        Assert.Equal(ZoneType.Stack, spell.Zone);
        Assert.True(game.Alice.ManaPool.IsEmpty);
    }

    private static Card GrantPaymentSpell(TestGame game, string cost)
    {
        var spell = new Artifact("Grant payment", cost);
        spell.SetController(game.Alice);
        return game.Place(game.Alice, spell, ZoneType.Hand);
    }

    private static async Task<List<Permanent>> PlaceIndependentGrantSources(TestGame game, string extraPermanent, int creatures, int lands)
    {
        await EnterWithNoCounterTargets(game, game.Alice);
        var sources = new List<Permanent>();
        for (var i = 0; i < creatures; i++)
        {
            var creature = (Permanent)game.Place(game.Alice, "Grizzly Bears");
            creature.ClearSummoningSickness();
            CountersService.Add(creature, CounterType.PlusOnePlusOne);
            sources.Add(creature);
        }

        var extra = (Permanent)game.Place(game.Alice, extraPermanent);
        extra.ClearSummoningSickness();
        if (extra.ClassState is { } level) Assert.True(level.LevelUp());
        if (Payment.AbilitiesOf(extra, game.Services.Effects).Count != 0) sources.Add(extra);
        for (var i = 0; i < lands; i++) sources.Add((Permanent)game.Place(game.Alice, i % 2 == 0 ? "Forest" : "Island"));
        return sources;
    }
}
