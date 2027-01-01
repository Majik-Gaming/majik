using Majik.Core.Abilities;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Costs;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Services;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Whole cards of the shield counter and unpreventable damage families, played from the hand.</summary>
[Trait("Category", "DeckCardBehaviour")]
public sealed class DamageHSituationsInAGameTests
{
    [Fact]
    public async Task ProtectionMagicShieldsUpToThreeCreaturesOfAnyPlayer()
    {
        using var game = Open(4);
        var bodies = game.Players.Select(p => Put(game, p, "Hill Giant")).ToArray();
        var spell = game.Place(game.Alice, "Protection Magic", ZoneType.Hand);
        game.AddMana(game.Alice, "1W");
        game.Script(game.Alice).QueueTargets([bodies[0], bodies[1], bodies[3]]);
        Assert.True(await game.CastAsync(game.Alice, spell));
        await game.ResolveAsync();
        Assert.Equal([1, 1, 0, 1], bodies.Select(Shields));
    }

    [Fact]
    public async Task BoonOfSafetyShieldsAndScriesAndDoesNeitherWithoutItsTarget()
    {
        using var game = Open(2, "Forest", "Island", "Swamp");
        var giant = Put(game, game.Bob, "Hill Giant");
        await Cast(game, game.Alice, "Boon of Safety", "W", giant);
        game.Script(game.Alice).QueueScryDecision(new Majik.Core.Keywords.ScryAction.ScryDecision([game.Alice.Zones.Library.CardsView[0]], []));
        var top = game.Alice.Zones.Library.CardsView[0];
        await game.ResolveAsync();
        Assert.Equal(1, Shields(giant));
        Assert.Same(top, game.Alice.Zones.Library.CardsView[^1]);

        await Cast(game, game.Alice, "Boon of Safety", "W", giant);
        top = game.Alice.Zones.Library.CardsView[0];
        game.Leave(giant, ZoneType.Exile);
        await game.ResolveAsync();
        Assert.Same(top, game.Alice.Zones.Library.CardsView[0]);
    }

    [Fact]
    public async Task BrokersVeteranShieldsACreatureAsItDies()
    {
        using var game = Open(2);
        var veteran = Put(game, game.Alice, "Brokers Veteran");
        var giant = Put(game, game.Alice, "Hill Giant");
        var theirs = Put(game, game.Bob, "Hill Giant");
        game.Script(game.Alice).QueueTargetChoice(request =>
        {
            Assert.DoesNotContain(theirs, request.LegalCandidates);
            return [giant];
        });
        game.Leave(veteran, ZoneType.Graveyard);
        await game.ResolveAsync();
        Assert.Equal(1, Shields(giant));
    }

    [Fact]
    public async Task DapperShieldmateIsLargerOnlyInItsControllersTurn()
    {
        using var game = Open(2);
        await Cast(game, game.Alice, "Dapper Shieldmate", "3W");
        await game.ResolveAsync();
        var mate = Of(game.Alice, "Dapper Shieldmate");
        Assert.Equal((1, 4), (Shields(mate), mate.GetEffectivePower()));
        game.SetTurn(game.Bob);
        Assert.Equal(2, mate.GetEffectivePower());
        using (game.Game.EnterScope()) game.Services.Effects.Register(ControlEffects.Gain(mate, game.Bob));
        Assert.Equal(4, mate.GetEffectivePower());
        Assert.Equal(1, Shields(mate));
    }

    [Fact]
    public async Task SingerShieldsAnotherCreatureAndGivesTheOthersFlash()
    {
        using var game = Open(2);
        var giant = Put(game, game.Alice, "Hill Giant");
        game.SetTurn(game.Bob, StepStateType.End);
        game.Script(game.Alice).QueueTargetChoice(request =>
        {
            Assert.DoesNotContain(request.LegalCandidates, c => c is Card { Name: "Singer of Swift Rivers" });
            return [giant];
        });
        await Cast(game, game.Alice, "Singer of Swift Rivers", "1GU");
        await game.ResolveAsync();
        Assert.Equal(1, Shields(giant));
        Assert.Equal(0, Shields(Of(game.Alice, "Singer of Swift Rivers")));
    }

    [Fact]
    public async Task WingshieldAgentLiftsAnotherCreatureAndNotItself()
    {
        using var game = Open(2, "Forest", "Forest", "Forest");
        var agent = (Permanent)await game.EnterAsync(game.Alice, "Wingshield Agent");
        agent.ClearSummoningSickness();
        var giant = Put(game, game.Alice, "Hill Giant");
        Assert.Equal(1, Shields(agent));
        game.Script(game.Alice).QueueAttackers(_ => new CombatPlan(
            [new AttackerDeclaration(agent, game.Bob), new AttackerDeclaration(giant, game.Bob)]));
        var lifted = false;
        game.Script(game.Alice).QueueTargetChoice(request =>
        {
            Assert.DoesNotContain(agent, request.LegalCandidates);
            return [giant];
        });
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            lifted = CombatAbilities.HasKeyword(giant, "Flying") && !CombatAbilities.HasKeyword(agent, "Flying");
            return PriorityAction.Pass;
        });
        await game.RunTurnAsync(game.Alice);
        Assert.True(lifted);
        Assert.False(CombatAbilities.HasKeyword(giant, "Flying"));
        Assert.Equal(15, game.Bob.LifeTotal);
    }

    [Theory]
    [InlineData(false, 20)]
    [InlineData(true, 15)]
    public async Task UnstableFootingStopsPreventionKickedOrNot(bool kicked, int life)
    {
        using var game = Open(2);
        var knight = Put(game, game.Bob, "Silver Knight");
        var giant = Put(game, game.Alice, "Hill Giant");
        await Cast(game, game.Alice, "Unstable Footing", kicked ? "3RR" : "R", kicked, kicked ? [game.Bob] : []);
        await game.ResolveAsync();
        Assert.Equal(life, game.Bob.LifeTotal);
        Assert.Equal(1, DamageFunnel.Deal(knight, 1, giant));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UrzasRageIsPreventedUnlessKicked(bool kicked)
    {
        using var game = Open(2);
        var titan = Put(game, game.Bob, "Sun Titan");
        CountersService.Add(titan, CounterType.PlusOnePlusOne, 6);
        CountersService.Add(titan, CounterType.Shield);
        await Cast(game, game.Alice, "Urza's Rage", kicked ? "10RR" : "2R", kicked, titan);
        await game.ResolveAsync();
        Assert.Equal(kicked ? 10 : 0, titan.MarkedDamage);
        Assert.Equal(0, Shields(titan));
        // Only that damage: the next is prevented again.
        CountersService.Add(titan, CounterType.Shield);
        Assert.Equal(0, DamageFunnel.Deal(titan, 1, Put(game, game.Alice, "Hill Giant")));
    }

    [Fact]
    public async Task ImpracticalJokeWithNoTargetStillStopsPrevention()
    {
        using var game = Open(2);
        var knight = Put(game, game.Bob, "Silver Knight");
        game.Script(game.Alice).QueueTargets([]);
        var spell = game.Place(game.Alice, "Impractical Joke", ZoneType.Hand);
        game.AddMana(game.Alice, "R");
        Assert.True(await game.CastAsync(game.Alice, spell));
        await game.ResolveAsync();
        Assert.Equal(1, DamageFunnel.Deal(knight, 1, Put(game, game.Alice, "Hill Giant")));
    }

    /// <summary>CR 615.12. Excruciator's damage in a fight and in combat goes through under any controller; the other
    /// fighter's does not, and none does once it has left.</summary>
    [Fact]
    public void ExcruciatorSuppressesOnlyItsOwnDamage()
    {
        using var game = Open(2);
        using var scope = game.Game.EnterScope();
        var source = Put(game, game.Alice, "Excruciator");
        var foe = Put(game, game.Bob, "Sun Titan");
        CountersService.Add(source, CounterType.Shield, 3);
        CountersService.Add(foe, CounterType.PlusOnePlusOne, 20);
        CountersService.Add(foe, CounterType.Shield, 3);
        Fx.Fight(source, foe);
        Assert.Equal((0, 7), (source.MarkedDamage, foe.MarkedDamage));
        Assert.Equal((2, 2), (Shields(source), Shields(foe)));
        game.Services.Effects.Register(ControlEffects.Gain(source, game.Bob));
        Assert.Equal(7, DamageFunnel.Deal(foe, 7, source, combat: true));
        source.SetPhasedStatus(new(game.Bob.Id));
        Assert.Equal(0, DamageFunnel.Deal(foe, 1, Put(game, game.Alice, "Hill Giant")));
    }

    /// <summary>CR 604.7, 702.26b. A creature that is gone can still deal damage, and its static ability no longer applies to it.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ExcruciatorsDamageCanBePreventedOnceItIsGone(bool phased)
    {
        using var game = Open(2);
        using var scope = game.Game.EnterScope();
        var source = Put(game, game.Alice, "Excruciator");
        var foe = Put(game, game.Bob, "Sun Titan");
        CountersService.Add(foe, CounterType.Shield, 2);
        var remembered = DamageSourceInfo.Of(source);
        Assert.Equal(1, DamageFunnel.DealWithResult(foe, 1, source, rememberedSource: remembered).Amount);
        if (phased) source.SetPhasedStatus(new(game.Alice.Id));
        else game.Leave(source, ZoneType.Graveyard);
        Assert.Equal(0, DamageFunnel.DealWithResult(foe, 1, source, rememberedSource: remembered).Amount);
        Assert.Equal(0, Shields(foe));
    }

    [Fact]
    public void ExcruciatorWithoutItsAbilityCanBePrevented()
    {
        using var game = Open(2);
        using var scope = game.Game.EnterScope();
        var source = Put(game, game.Alice, "Excruciator");
        var foe = Put(game, game.Bob, "Sun Titan");
        CountersService.Add(foe, CounterType.Shield, 2);
        Assert.Equal(1, DamageFunnel.Deal(foe, 1, source));
        ((Permanent)game.Place(game.Bob, "Lignify")).AttachTo(source);
        Assert.Equal(0, DamageFunnel.Deal(foe, 1, source));
    }

    /// <summary>CR 702.15b, 702.90. Prevented damage gives no life, no poison and no counters, unpreventable does.</summary>
    [Theory]
    [InlineData(false, 0, 20)]
    [InlineData(true, 2, 22)]
    public void PreventedDamageHasNoResults(bool unpreventable, int dealt, int life)
    {
        using var game = Open(2);
        using var scope = game.Game.EnterScope();
        var target = Put(game, game.Bob, "Rumbling Baloth");
        CountersService.Add(target, CounterType.Shield);
        if (unpreventable) DamageFunnel.DamageCantBePreventedThisTurn(game.Services.Replacements);
        Assert.Equal(dealt, DamageFunnel.Deal(target, 2, Put(game, game.Alice, "Vampire Nighthawk")));
        Assert.Equal(life, game.Alice.LifeTotal);
        Assert.Equal(unpreventable, target.WasDealtDamageThisTurn);
    }

    /// <summary>CR 613.1f, 615.5. A Phantom with no abilities prevents nothing; one that loses its counters goes on.</summary>
    [Fact]
    public void APhantomWithoutItsAbilityIsDealtTheDamage()
    {
        using var game = Open(2);
        using var scope = game.Game.EnterScope();
        var phantom = Put(game, game.Alice, "Phantom Centaur");
        CountersService.Add(phantom, CounterType.PlusOnePlusOne, 3);
        var giant = Put(game, game.Bob, "Hill Giant");
        Assert.Equal(0, DamageFunnel.Deal(phantom, 3, giant));
        Assert.Equal(2, phantom.Counters.Count(CounterType.PlusOnePlusOne));
        ((Permanent)game.Place(game.Bob, "Lignify")).AttachTo(phantom);
        Assert.Equal(1, DamageFunnel.Deal(phantom, 1, giant));
        Assert.Equal(2, phantom.Counters.Count(CounterType.PlusOnePlusOne));
    }

    /// <summary>CR 704.5f, 510.2. The hit that takes the last counter is prevented, and the 0/0 dies.</summary>
    [Fact]
    public async Task APhantomDiesAfterTheHitThatTakesItsLastCounter()
    {
        using var game = Open(2);
        var phantom = (Permanent)await game.EnterAsync(game.Alice, "Phantom Nomad");
        var giant = Put(game, game.Bob, "Hill Giant");
        await Hit(game, phantom, giant, 3);
        await game.ResolveAsync();
        Assert.True(phantom.IsPresentOnBattlefield);
        await Hit(game, phantom, giant, 3);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, phantom.Zone);
    }

    /// <summary>CR 616.1. A Phantom with a shield counter loses one or the other to one event, never both.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task APhantomWithAShieldCounterLosesTheOneItsControllerChooses(int order)
    {
        using var game = Open(4);
        var phantom = (Permanent)await game.EnterAsync(game.Alice, "Phantom Centaur");
        CountersService.Add(phantom, CounterType.Shield);
        game.Script(game.Alice).QueueReplacementOrder(order);
        await Hit(game, phantom, Put(game, game.Bob, "Hill Giant"), 3);
        var asked = Assert.Single(game.Script(game.Alice).ReplacementOrdersAsked);
        var shield = asked[order].Contains("shield", StringComparison.OrdinalIgnoreCase);
        Assert.Equal(shield ? (0, 3) : (1, 2), (Shields(phantom), phantom.Counters.Count(CounterType.PlusOnePlusOne)));

        // CR 615.12. Damage that can't be prevented takes both.
        DamageFunnel.DamageCantBePreventedThisTurn(game.Services.Replacements);
        CountersService.Add(phantom, CounterType.Shield);
        var before = (Shields(phantom), phantom.Counters.Count(CounterType.PlusOnePlusOne));
        await Hit(game, phantom, Of(game.Bob, "Hill Giant"), 1);
        Assert.Equal((before.Item1 - 1, before.Item2 - 1), (Shields(phantom), phantom.Counters.Count(CounterType.PlusOnePlusOne)));
        Assert.Equal(1, phantom.MarkedDamage);
    }

    /// <summary>CR 707.2. A copy of a Phantom has the ability and none of the counters.</summary>
    [Fact]
    public async Task ACloneOfAPhantomPreventsWithoutCounters()
    {
        using var game = Open(2);
        var phantom = (Permanent)await game.EnterAsync(game.Alice, "Phantom Centaur");
        CountersService.Add(phantom, CounterType.PlusOnePlusOne, 4);
        game.Script(game.Bob).QueueFromPile(phantom);
        var clone = (Permanent)await game.EnterAsync(game.Bob, "Clone");
        Assert.Equal("Phantom Centaur", game.Services.Effects.Compute(clone).Name);
        Assert.Equal(3, clone.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(0, DamageFunnel.Deal(clone, 5, phantom));
        Assert.Equal((2, 7), (clone.Counters.Count(CounterType.PlusOnePlusOne), phantom.Counters.Count(CounterType.PlusOnePlusOne)));
    }

    [Fact]
    public async Task PhantomNishobaGainsLifeForTheDamageItDeals()
    {
        using var game = Open(2, "Forest", "Forest");
        var nishoba = (Permanent)await game.EnterAsync(game.Alice, "Phantom Nishoba");
        nishoba.ClearSummoningSickness();
        var wall = Put(game, game.Bob, "Rumbling Baloth");
        game.Script(game.Alice).QueueAttackers(_ => new CombatPlan([new AttackerDeclaration(nishoba, game.Bob)]));
        game.Script(game.Bob).QueueBlockers(new BlockPlan([new BlockerDeclaration(wall, nishoba)]));
        await game.RunTurnAsync(game.Alice);
        Assert.Equal((27, 17), (game.Alice.LifeTotal, game.Bob.LifeTotal));
        Assert.Equal(6, nishoba.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(ZoneType.Graveyard, wall.Zone);
    }

    /// <summary>CR 702.16c, 702.16f. Unpreventable damage does not lift the rest of protection.</summary>
    [Fact]
    public async Task ProtectionStillStopsTargetingAndBlockingWhenDamageCannotBePrevented()
    {
        using var game = Open(2);
        var knight = Put(game, game.Bob, "Silver Knight");
        await Cast(game, game.Alice, "Flaring Pain", "1R");
        await game.ResolveAsync();
        var combust = game.Place(game.Alice, "Lightning Bolt", ZoneType.Hand);
        game.AddMana(game.Alice, "R");
        game.Script(game.Alice).QueueTargetChoice(request =>
        {
            Assert.DoesNotContain(knight, request.LegalCandidates);
            return [game.Bob];
        });
        Assert.True(await game.CastAsync(game.Alice, combust));
    }

    /// <summary>CR 122.1c, 701.8. A shield counter on a noncreature permanent, a land and an attached Aura's host.</summary>
    [Theory]
    [InlineData("Stone Rain", "2R", "Forest")]
    [InlineData("Vindicate", "1WB", "Pacifism")]
    [InlineData("Vindicate", "1WB", "Jace Beleren")]
    public async Task ADestroyedPermanentKeepsItselfForOneCounter(string spell, string mana, string name)
    {
        using var game = Open(2);
        var victim = Put(game, game.Bob, name);
        if (name == "Pacifism") victim.AttachTo(Put(game, game.Bob, "Hill Giant"));
        CountersService.Add(victim, CounterType.Shield);
        await Cast(game, game.Alice, spell, mana, victim);
        await game.ResolveAsync();
        Assert.True(victim.IsPresentOnBattlefield);
        Assert.Equal(0, Shields(victim));
        await Cast(game, game.Alice, spell, mana, victim);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, victim.Zone);
    }

    private static async Task Hit(TestGame game, Permanent target, Permanent source, int amount)
    {
        using var scope = game.Game.EnterScope();
        var context = ResolutionContext.For(game.Bob, game.Script(game.Bob), game.Context(game.Bob), null);
        await DamageFunnel.DealTogetherAsync([new(target, amount, source)], context);
    }

    private static Task Cast(TestGame game, Player player, string name, string mana, params object[] targets) =>
        Cast(game, player, name, mana, kicked: false, targets);

    private static async Task Cast(TestGame game, Player player, string name, string mana, bool kicked, params object[] targets)
    {
        var spell = game.Place(player, name, ZoneType.Hand);
        game.AddMana(player, mana);
        foreach (var target in targets) game.Script(player).QueueTargets([target]);
        IReadOnlyList<IAdditionalCost> kicker = kicked ? PrintedCastCosts.Kicker(spell) is { } price ? [price] : [new KickerPayment(spell.Ref, 0, Assert.Single(spell.PrintedKickers))] : [];
        Assert.True(await game.ActAsync(player, new PriorityAction.CastSpell(spell, [], AdditionalCosts: kicker)),
            string.Join("; ", game.Script(player).ActionsReversed));
    }

    private static int Shields(Permanent card) => card.Counters.Count(CounterType.Shield);

    private static Permanent Of(Player player, string name) =>
        Assert.Single(player.Zones.Battlefield.GetCards().OfType<Permanent>(), card => card.Name == name);

    private static Permanent Put(TestGame game, Player player, string name)
    {
        var card = (Permanent)game.Place(player, name);
        card.ClearSummoningSickness();
        return card;
    }

    private static TestGame Open(int seats, params string[] deck)
    {
        var seat = new TestSeat(Deck: deck.Length == 0 ? ["Forest", "Forest", "Forest", "Forest"] : deck);
        var game = new TestGame(seat, seat, seats > 2 ? seat : null, dave: seats > 3 ? seat : null);
        game.SetTurn(game.Alice);
        return game;
    }
}
