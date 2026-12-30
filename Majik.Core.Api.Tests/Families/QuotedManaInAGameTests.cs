using Majik.Core.Abilities;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Payments;
using Majik.Core.Players.Agents;
using Majik.Core.Targeting;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[OwnCardRows("a payment beside each giver: how many states its search takes, and where an Aura goes")]
public sealed partial class QuotedManaInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACreatureCanPayInAChosenColorOnlyWhileItsControllerHasTheGrant(int seats)
    {
        const string name = "Cryptolith Rite";
        var generated = DefinitionGenerator.Generate(EmbeddedCardRepository.Shared.GetByName(name)!);
        Assert.True(generated.Card is not null, string.Join(", ", generated.Refusals));
        var extra = seats == 4 ? new TestSeat() : null;
        using var game = new TestGame(carol: extra, dave: extra,
            definitions: new Dictionary<string, CardDefinition> { [name] = generated.Card!.Definition });
        var bearer = (Permanent)await game.EnterAsync(game.Alice, "Grizzly Bears");
        var rite = await game.EnterAsync(game.Alice, name);
        Assert.Empty(Payment.AbilitiesOf(rite, game.Services.Effects));
        Assert.All(Payment.AbilitiesOf(bearer, game.Services.Effects), mana => Assert.False(mana.CanActivate()));

        var steal = ControlEffects.Gain(bearer, game.Bob);
        game.Services.Effects.Register(steal);
        Assert.Empty(Payment.AbilitiesOf(bearer, game.Services.Effects));
        game.Services.Effects.Unregister(steal);
        bearer.ClearSummoningSickness();

        var spell = game.Place(game.Alice, "Merfolk of the Pearl Trident", ZoneType.Hand);
        game.Script(game.Alice).QueueMana(request => request.AnswerFrom([bearer]));
        Assert.True(await game.CastAsync(game.Alice, spell));
        Assert.True(bearer.IsTapped);
        Assert.True(game.Alice.ManaPool.IsEmpty);
        await game.ResolveAsync();
        Assert.True(spell.IsPresentOnBattlefield);

        game.Leave(rite, ZoneType.Graveyard);
        Assert.Empty(Payment.AbilitiesOf(bearer, game.Services.Effects));
    }

    [Theory]
    [InlineData(1, 2)]
    [InlineData(3, 6)]
    [InlineData(5, 10)]
    [InlineData(7, 14)]
    public void PaymentUsesAllNeededBearersOnceInTheExactNumberOfStates(int count, long states)
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Cryptolith Rite");
        var creatures = Enumerable.Range(0, count).Select(_ => game.Place(game.Alice, "Grizzly Bears")).ToArray();
        var forests = Enumerable.Range(0, count).Select(_ => game.Place(game.Alice, "Forest")).ToArray();
        game.Enter(game.Alice, "Hill Giant"); // A creature that entered this turn is unavailable.
        var cost = string.Concat(Enumerable.Repeat("{U}{G}", count));
        var request = TestPayments.Request(game.Alice, cost);
        ManaPaymentResolver.ResetSearchStates();
        var plan = Assert.IsType<PaymentPlan>(request.Proposal);
        Assert.Equal(states, ManaPaymentResolver.SearchStatesTotal);
        Assert.Null(request.Check(PaymentAnswer.Of(plan)));
        Assert.Equal(count * 2, plan.Activations.Length);
        var needed = creatures.Concat(forests).Select(card => card.Ref).ToHashSet();
        Assert.True(needed.SetEquals(plan.Activations.Select(use => use.Source)));
        Assert.True(needed.Select(card => card.CardId).ToHashSet()
            .SetEquals(request.Options.Sources.Select(source => source.Source.InstanceId)));
    }

    [Fact]
    public async Task SacrificingTheGiverStopsTheGrantInTheMiddleOfPayment()
    {
        using var game = new TestGame();
        var bearer = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var altar = (Permanent)game.Place(game.Alice, "Phyrexian Altar");
        var rite = (Permanent)game.Place(game.Alice, "Cryptolith Rite");
        game.Services.Effects.Register(TypeEffects.AddType(rite, CardType.Creature));
        game.Services.Effects.Register(PtEffects.AnimatedBasePt(rite, 2, 2, untilEndOfTurn: false));
        rite.Tap();
        var tap = Use(bearer, "{U}");
        var sacrifice = Use(altar, "{R}") with { CostObjects = [rite] };
        var spell = game.Place(game.Alice, "Stormchaser Mage", ZoneType.Hand);
        var request = TestPayments.Request(game.Alice, spell.ManaCost, spell);
        Assert.NotNull(request.Check(PaymentAnswer.Of(request.PlanWith([sacrifice, tap]))));
        var legal = request.PlanWith([tap, sacrifice]);
        Assert.Null(request.Check(PaymentAnswer.Of(legal)));
        var paid = await Payment.ExecuteAsync(request.Cost, legal, request.Context, game.Context());
        Assert.True(paid.Paid, paid.Failure);
        Assert.Equal(ZoneType.Graveyard, rite.Zone);
        Assert.Empty(Payment.AbilitiesOf(bearer, game.Services.Effects));
        Assert.True(bearer.IsTapped);
        Assert.True(game.Alice.ManaPool.IsEmpty);

        ManaAbilityUse Use(Permanent source, string mana) => Payment.UseOf(
            Assert.Single(Payment.AbilitiesOf(source, game.Services.Effects), a => a.ManaGenerated == ManaCost.Parse(mana)),
            game.Services.Effects);
    }

    [Theory]
    [InlineData("Sheltered Aerie")]
    [InlineData("New Horizons")]
    public async Task TheAuraFollowsItsHostAndFallsOffWhenTheHostStopsBeingALand(string name)
    {
        using var game = new TestGame();
        var first = (Permanent)game.Place(game.Bob, "Forest");
        var second = (Permanent)game.Place(game.Bob, "Island");
        var other = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var aura = (Permanent)game.Place(game.Alice, name, ZoneType.Hand);
        game.AddMana(game.Alice, "2G");
        Assert.True(await game.CastAsync(game.Alice, aura, first));
        await game.ResolveAsync();
        Assert.Same(first, aura.AttachedTo);
        var mana = DoubleBlue(first);
        Assert.Same(game.Bob, mana.Controller);

        aura.AttachAura(second);
        Assert.DoesNotContain(Payment.AbilitiesOf(first, game.Services.Effects), ability => ability == mana);
        game.Services.Effects.Register(ControlEffects.Gain(second, game.Alice));
        Assert.Same(game.Alice, DoubleBlue(second).Controller);
        game.Services.Effects.Register(new DefinedStaticEffect(
            ContinuousEffectDef.Of(Selector.Permanents(ObjectFilter.Is(CardType.Land)),
                new LayerPart.Type(TypeChange.Remove(types: [CardType.Land]))), Layer.Type, other));
        Assert.DoesNotContain(Payment.AbilitiesOf(second, game.Services.Effects), ability => ability.ManaGenerated.Blue == 2);
        game.CheckStateBasedActions();
        Assert.Equal(ZoneType.Graveyard, aura.Zone);
        Assert.DoesNotContain(Payment.AbilitiesOf(second, game.Services.Effects), ability => ability.ManaGenerated.Blue == 2);

        IManaAbility DoubleBlue(Permanent land) =>
            Assert.Single(Payment.AbilitiesOf(land, game.Services.Effects), ability => ability.ManaGenerated.Blue == 2);
    }

    // CR 601.2g, 605.3a: a Spawn that was given a tap ability is tapped for one mana, then sacrificed for another.
    [Fact]
    public async Task ASpawnCanBeTappedAndThenSacrificedInOnePayment()
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Cryptolith Rite");
        var spawn = TokenFactory.CreateEldraziSpawn(game.Alice, game.Services.Zones);
        spawn.ClearSummoningSickness();
        var abilities = Payment.AbilitiesOf(spawn, game.Services.Effects);
        var tap = Payment.UseOf(abilities.Single(a => a.ManaGenerated.Blue == 1), game.Services.Effects);
        var sacrifice = Payment.UseOf(abilities.Single(a => !a.TapsAsCost), game.Services.Effects);
        Assert.Equal(ManaAffordability.Impossible, TestPayments.Request(game.Alice, "{2}{U}").Affordability);
        var request = TestPayments.Request(game.Alice, "{1}{U}");
        Assert.NotNull(request.Check(PaymentAnswer.Of(request.PlanWith([sacrifice, tap]))));
        var plan = request.PlanWith([tap, sacrifice]);
        Assert.Null(request.Check(PaymentAnswer.Of(plan)));
        var paid = await Payment.ExecuteAsync(request.Cost, plan, request.Context, game.Context());
        Assert.True(paid.Paid, paid.Failure);
        Assert.False(spawn.IsPresentOnBattlefield);
        Assert.True(game.Alice.ManaPool.IsEmpty);
    }

    // A board of sources with two uses each is judged from what they make together, not by trying every order.
    [Theory]
    [InlineData("A Realm Reborn", 1)]
    [InlineData("Cryptolith Rite", 1)]
    [InlineData("Citanul Hierophants", 1)]
    [InlineData("A Realm Reborn", 8)]
    [InlineData("Path of Annihilation", 8)]
    public void TheMostSpawnsCanPayIsFoundAtOnce(string giver, int spawns)
    {
        using var game = new TestGame();
        game.Place(game.Alice, giver);
        foreach (var name in new[] { "Plains", "Island", "Mountain", "Swamp", "Forest", "Manalith", "Sol Ring" })
            game.Place(game.Alice, name);
        TokenFactory.CreateTreasure(game.Alice, game.Services.Zones);
        for (var made = 0; made < spawns; made++)
            TokenFactory.CreateEldraziSpawn(game.Alice, game.Services.Zones).ClearSummoningSickness();
        // Seven lands and artifacts make eight, the Treasure one, each Spawn two, and Citanul Hierophants taps itself.
        var most = 9 + 2 * spawns + (giver == "Citanul Hierophants" ? 1 : 0);
        ManaPaymentResolver.ResetSearchStates();
        Assert.Equal(ManaAffordability.Payable, TestPayments.Request(game.Alice, $"{{{most - 5}}}{{W}}{{U}}{{B}}{{R}}{{G}}").Affordability);
        Assert.InRange(ManaPaymentResolver.SearchStatesTotal, 1, 200);
        ManaPaymentResolver.ResetSearchStates();
        var over = TestPayments.Request(game.Alice, $"{{{most - 4}}}{{W}}{{U}}{{B}}{{R}}{{G}}");
        Assert.Equal(ManaAffordability.Impossible, over.Affordability);
        Assert.Null(over.Proposal);
        Assert.InRange(ManaPaymentResolver.SearchStatesTotal, 0, 50);
    }

    [Fact]
    public void PaymentKeepsTheCreatureAvailableToBlockAndNeverTapsItTwice()
    {
        using var game = new TestGame();
        var bear = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        game.Place(game.Alice, "Cryptolith Rite");
        game.Place(game.Alice, "Cryptolith Rite");
        Assert.Equal(10, Payment.AbilitiesOf(bear, game.Services.Effects).Count);
        Assert.Null(TestPayments.Request(game.Alice, "{U}{U}").Proposal);
        var land = game.Place(game.Alice, "Island");
        var request = TestPayments.Request(game.Alice, "{U}");
        var plan = Assert.IsType<PaymentPlan>(request.Proposal);
        Assert.Equal(land.Ref, Assert.Single(plan.Activations).Source);
    }

    [Fact]
    public void AGrantUsesLayerSixOrderAndTracksPhasingWithoutChangingIdentity()
    {
        using var game = new TestGame();
        var bear = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var earlier = AbilityEffects.LoseAll(bear);
        game.Services.Effects.Register(earlier);
        var rite = (Permanent)game.Place(game.Alice, "Cryptolith Rite");
        Assert.Equal(5, ManaCount());
        var later = AbilityEffects.LoseAll(bear);
        game.Services.Effects.Register(later);
        Assert.Equal(0, ManaCount());
        game.Services.Effects.Unregister(later);
        Assert.Equal(5, ManaCount());

        var identity = rite.Ref;
        rite.SetPhasedStatus(new(game.Alice.Id));
        Assert.Equal(0, ManaCount());
        rite.SetPhasedStatus(null);
        Assert.Equal(identity, rite.Ref);
        Assert.Equal(5, ManaCount());

        int ManaCount() => Payment.AbilitiesOf(bear, game.Services.Effects).Count;
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(100)]
    public void SettledLayersReuseTheGrantForEveryBearer(int count)
    {
        using var game = new TestGame();
        var bears = Enumerable.Range(0, count).Select(_ => (Permanent)game.Place(game.Alice, "Grizzly Bears")).ToArray();
        game.Place(game.Alice, "Cryptolith Rite");
        var effects = game.Services.Effects;
        var abilities = bears.Select(bear => Payment.AbilitiesOf(bear, effects).ToArray()).ToArray();
        Assert.Equal(count * 5, abilities.Sum(outputs => outputs.Length));
        foreach (var bear in bears) effects.ContainsKeyword(bear, "Haste", null);
        AllocationMeasurement.MeasureBytes(() =>
        {
            for (var pass = 0; pass < 100; pass++)
            foreach (var bear in bears)
                effects.ContainsKeyword(bear, "Haste", null);
        }).AtMost(0);
        for (var index = 0; index < bears.Length; index++)
            Assert.Equal(abilities[index], Payment.AbilitiesOf(bears[index], effects), ReferenceEqualityComparer.Instance);
    }
}
