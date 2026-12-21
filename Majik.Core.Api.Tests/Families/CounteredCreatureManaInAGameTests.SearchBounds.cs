using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Payments;
using Majik.Core.Services;
using Majik.Core.Targeting;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class CounteredCreatureManaInAGameTests
{
    private const int IndependentGrantStateBound = 1_024;

    // CR 605.3a, 613: the effects on these boards leave the grant available
    // throughout payment, including when a Treasure leaves.
    [Theory]
    [InlineData("Paradise Druid")]
    [InlineData("Dungrove Elder")]
    [InlineData("Innkeeper's Talent")]
    [InlineData("Agatha's Soul Cauldron")]
    [InlineData("Caged Sun")]
    [InlineData("Klothys, God of Destiny")]
    [InlineData("Bello, Bard of the Brambles")]
    [InlineData("Heliod, Sun-Crowned")]
    [InlineData("Magus of the Moon")]
    [InlineData("Harbinger of the Seas")]
    [InlineData("Heartless Summoning")]
    [InlineData("Fervor")]
    [InlineData("Blood Moon")]
    public async Task UnrelatedCharacteristicsKeepGrantPaymentsBounded(string extraPermanent)
    {
        // Check the smaller board first so a regression does not exhaust memory on the larger one.
        await AssertBoundedOfferAndCast(extraPermanent, 5, 5);
        await AssertBoundedNamedTreasureCast(extraPermanent, 5, 5);
        await AssertBoundedOfferAndCast(extraPermanent, 8, 10);
        await AssertBoundedNamedTreasureCast(extraPermanent, 8, 10);
    }

    [Theory]
    [InlineData("Magus of the Moon", "Reflecting Pool", "{R}", "{R}{B}{G}")]
    [InlineData("Caged Sun", "Forest", "{G}", "{B}{G}{G}{G}")]
    public async Task ADepartureThatChangesLandManaKeepsTapsOrdered(string departingName, string landName,
        string landOutput, string cost)
    {
        using var game = new TestGame();
        await EnterWithNoCounterTargets(game, game.Alice);
        var creature = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        creature.ClearSummoningSickness();
        CountersService.Add(creature, CounterType.PlusOnePlusOne);
        var departing = (Permanent)game.Place(game.Alice, departingName);
        var manaTrigger = ColorChoice.Of(departing);
        if (manaTrigger is not null)
        {
            manaTrigger.Choose(ManaColor.Green);
            game.Services.Effects.Register(TypeEffects.AddType(departing, CardType.Creature));
            game.Services.Effects.Register(PtEffects.AnimatedBasePt(departing, 6, 6, untilEndOfTurn: false));
        }
        var land = (Permanent)game.Place(game.Alice, landName);
        var outlet = (Permanent)game.Place(game.Alice, "Phyrexian Altar");
        var landMana = AbilityMaking(land, landOutput);
        var sacrificeMana = AbilityMaking(outlet, "{B}");
        Assert.Equal(TapOrder.Distinct, ManaPaymentState.TypePaymentOrder(game.Alice,
            new HashSet<ICard> { departing }, counters: null, possibleActivations: [landMana, sacrificeMana]));

        var spell = GrantPaymentSpell(game, cost);
        var request = TestPayments.Request(game.Alice, cost, spell);
        var landTap = Payment.UseOf(landMana, game.Services.Effects);
        var sacrifice = Payment.UseOf(sacrificeMana, game.Services.Effects) with { CostObjects = [departing] };
        var grantTap = new ManaAbilityUse(creature.Ref, 0);
        if (manaTrigger is null)
            Assert.NotNull(request.Check(PaymentAnswer.Of(request.PlanWith([sacrifice, landTap, grantTap]))));
        var plan = request.PlanWith([landTap, sacrifice, grantTap]);
        Assert.Null(request.Check(PaymentAnswer.Of(plan)));
        Assert.Contains(plan.Units, unit => unit.Source == land.Ref);
        Assert.Contains(plan.Units, unit => unit.Source == creature.Ref);
        Assert.Contains(plan.Units, unit => unit.Source == outlet.Ref);
        if (manaTrigger is not null) Assert.Contains(plan.Units, unit => unit.Source == departing.Ref);
        game.Script(game.Alice).QueueMana(_ => PaymentAnswer.Of(plan));
        Assert.True(await game.CastAsync(game.Alice, spell));
        Assert.Equal(ZoneType.Graveyard, departing.Zone);
        Assert.True(game.Alice.ManaPool.IsEmpty);

        IManaAbility AbilityMaking(Permanent source, string mana) =>
            Assert.Single(Payment.AbilitiesOf(source, game.Services.Effects), a => a.ManaGenerated == ManaCost.Parse(mana));
    }

    [Fact]
    public void AConditionalAbilityRemovalCanChangeManaTriggerRegistration()
    {
        using var game = new TestGame();
        var sun = (Permanent)game.Place(game.Alice, "Caged Sun");
        ColorChoice.Of(sun)!.Choose(ManaColor.Green);
        game.Place(game.Alice, "Forest");
        var source = (Permanent)game.Place(game.Bob, "Sol Ring");
        source.AttachTo(sun);
        var condition = ObjectFilter.OnTheBattlefield(ObjectFilter.Named("Forest") & ObjectFilter.Tapped);
        game.Services.Effects.Register(new DefinedStaticEffect(
            ContinuousEffectDef.Of(new AttachedToSelector(condition), new LayerPart.Abilities(AbilityChange.RemoveAll)),
            Layer.Abilities, source));

        Assert.Equal(TapOrder.Distinct, ManaPaymentState.TypePaymentOrder(game.Alice, new HashSet<ICard>(), counters: null));
    }

    private static async Task AssertBoundedOfferAndCast(string extraPermanent, int creatures, int lands)
    {
        using var game = new TestGame();
        var (sources, bonus) = await PlaceIndependentGrantSources(game, extraPermanent, creatures, lands);
        sources.Add((Permanent)game.Place(game.Alice, "Reflecting Pool"));
        if (bonus > 0) bonus++; // Reflecting Pool can also tap for the chosen color.
        var total = sources.Count + bonus;
        var offered = GrantPaymentSpell(game, $"{{{total - 3}}}{{G}}{{G}}");
        var request = TestPayments.Request(game.Alice, offered.ManaCost, offered);

        ManaPaymentResolver.ResetSearchStates();
        var plan = Assert.IsType<PaymentPlan>(request.Proposal);
        Assert.InRange(ManaPaymentResolver.SearchStatesTotal, 1, IndependentGrantStateBound);
        Assert.Equal(sources.Count - 1, plan.Activations.Length);
        Assert.Null(request.Check(PaymentAnswer.Of(plan)));

        game.SetTurn(game.Alice);
        var impossible = GrantPaymentSpell(game, $"{{{total + 1}}}");
        ManaPaymentResolver.ResetSearchStates();
        Assert.Null(TestPayments.Request(game.Alice, impossible.ManaCost, impossible).Proposal);
        Assert.InRange(ManaPaymentResolver.SearchStatesTotal, 0, IndependentGrantStateBound);

        ManaPaymentResolver.ResetSearchStates();
        var legal = PriorityLegalActions.Build(game.Context(game.Alice), game.Services.Effects);
        Assert.Contains(offered.InstanceId, legal.CastableCardIds);
        Assert.DoesNotContain(impossible.InstanceId, legal.CastableCardIds);
        Assert.InRange(ManaPaymentResolver.SearchStatesTotal, 1, IndependentGrantStateBound);

        var named = GrantPaymentSpell(game, $"{{{total - 2}}}{{G}}{{G}}");
        await AssertBoundedNamedCast(game, sources, named);
        Assert.All(sources, source => Assert.True(source.IsTapped));
    }

    private static async Task AssertBoundedNamedTreasureCast(string extraPermanent, int creatures, int lands)
    {
        using var game = new TestGame();
        var (sources, bonus) = await PlaceIndependentGrantSources(game, extraPermanent, creatures, lands);
        var treasure = TokenFactory.CreateTreasure(game.Alice, game.Services.Zones);
        var treasureRef = treasure.Ref;
        sources.Add(treasure);

        // The exact total needs every named source, including the Treasure.
        var named = GrantPaymentSpell(game, $"{{{sources.Count + bonus - 2}}}{{R}}{{G}}");
        game.SetTurn(game.Alice);
        ManaPaymentResolver.ResetSearchStates();
        Assert.Contains(named.InstanceId, PriorityLegalActions.Build(game.Context(game.Alice), game.Services.Effects).CastableCardIds);
        Assert.InRange(ManaPaymentResolver.SearchStatesTotal, 1, IndependentGrantStateBound);
        var plan = await AssertBoundedNamedCast(game, sources, named);
        Assert.Equal(treasureRef, Assert.Single(plan.Units, unit => unit.Color == ManaColor.Red).Source);
        Assert.All(sources.Where(source => source != treasure), source => Assert.True(source.IsTapped));
        Assert.NotEqual(ZoneType.Battlefield, treasure.Zone);
    }

    private static async Task<PaymentPlan> AssertBoundedNamedCast(TestGame game, IReadOnlyList<Permanent> sources, Card spell)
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
        return plan;
    }

    private static Card GrantPaymentSpell(TestGame game, string cost)
    {
        var spell = new Artifact("Grant payment", cost);
        spell.SetController(game.Alice);
        return game.Place(game.Alice, spell, ZoneType.Hand);
    }

    private static async Task<(List<Permanent> Sources, int Bonus)> PlaceIndependentGrantSources(
        TestGame game, string extraPermanent, int creatures, int lands)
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
        var bonus = 0;
        if (ColorChoice.Of(extra) is { } choice)
        {
            choice.Choose(ManaColor.Green);
            bonus = (lands + 1) / 2;
        }
        return (sources, bonus);
    }
}
