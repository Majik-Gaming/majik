using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using static Majik.Core.Api.Tests.Families.WatchedAttackCohortInAGameTests;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class WatchedEventConditionsInAGameTests
{
    // CR 701.10a, 613.4c: to double is to add the power the creature has as the ability resolves, negative power too.
    // CR 514.2: the bonus ends at the cleanup step.
    [Theory]
    [InlineData("Devilish Valet", 2)]
    [InlineData("Devilish Valet", 4)]
    [InlineData("Tifa Lockhart", 2)]
    [InlineData("Tifa Lockhart", 4)]
    [Validates("Devilish Valet", 2)]
    [Validates("Tifa Lockhart", 2)]
    public async Task EachEntryDoublesThePowerOfThatMoment(string card, int seats)
    {
        using var game = Seats(seats);
        var you = game.Alice;
        var opponent = game.Players[^1];
        var land = card == "Tifa Lockhart";
        var entrant = land ? "Forest" : "Grizzly Bears";
        game.SetTurn(you);
        var source = (Permanent)game.Place(you, card);
        var power = source.GetEffectivePower();
        var toughness = source.GetEffectiveToughness();
        async Task Enters(Player who, int expected)
        {
            game.Enter(who, entrant);
            await game.ResolveAsync();
            Assert.Equal((expected, toughness), (source.GetEffectivePower(), source.GetEffectiveToughness()));
        }

        await Enters(opponent, power);
        await Enters(you, power * 2);
        await Enters(you, power * 4);
        await game.RunTurnAsync(you, 2);
        Assert.Equal(power, source.GetEffectivePower());

        // Two at once are two firings.
        game.SetTurn(you);
        if (land)
        {
            game.Place(you, "Forest", ZoneType.Graveyard);
            game.Place(you, "Forest", ZoneType.Graveyard);
        }
        var spell = game.Place(you, land ? "Splendid Reclamation" : "Raise the Alarm", ZoneType.Hand);
        game.AddMana(you, land ? "{3}{G}" : "{1}{W}");
        Assert.True(await game.CastAsync(you, spell), CastRefusals(game));
        await game.ResolveAsync();
        Assert.Equal((power * 4, toughness), (source.GetEffectivePower(), source.GetEffectiveToughness()));
        await game.RunTurnAsync(you, 3);
        Assert.Equal(power, source.GetEffectivePower());

        game.SetTurn(you);
        var shrink = game.Place(you, "Hydrosurge", ZoneType.Hand);
        game.AddMana(you, "{U}");
        Assert.True(await game.CastAsync(you, shrink, source), CastRefusals(game));
        await game.ResolveAsync();
        Assert.Equal(power - 5, source.GetEffectivePower());
        await Enters(you, (power - 5) * 2);
    }

    // CR 109.5, 303.4m: "your upkeep" is the Aura's controller's. CR 608.2h: an Aura that has left still says which creature.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates("Forced Adaptation", 2)]
    public async Task TheAdaptationCountsItsControllersUpkeepsAndRemembersItsCreature(int seats)
    {
        foreach (var (auraLeaves, creatureLeaves, grows) in new[]
                 {
                     (false, false, true), (true, false, true), (true, true, false),
                 })
        {
            using var game = Seats(seats);
            var you = game.Alice;
            var opponent = game.Players[^1];
            var creature = Bear(game, opponent);
            var aura = (Permanent)game.Place(you, "Forced Adaptation");
            aura.AttachAura(creature);
            game.SetTurn(opponent);
            await game.BeginStepAsync(StepStateType.Upkeep);
            Assert.Equal(0, creature.Counters.Count(CounterType.PlusOnePlusOne));

            var fired = false;
            game.SetTurn(you);
            game.Script(you).QueuePriorityAt(StepStateType.Upkeep, _ =>
            {
                fired = HasFired(game, aura);
                if (auraLeaves) game.Leave(aura, ZoneType.Exile);
                if (creatureLeaves) game.Leave(creature, ZoneType.Exile);
                return PriorityAction.Pass;
            });
            await game.BeginStepAsync(StepStateType.Upkeep);
            Assert.True(fired);
            Assert.Equal(grows ? 1 : 0, creature.Counters.Count(CounterType.PlusOnePlusOne));
        }
    }

    // CR 603.4, 608.2c: the words stand at the end of the instruction, so they are asked only as it resolves.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates("Scourge of Numai", 1)]
    public async Task ScourgeAsksForAnOgreOnlyAsItResolves(int seats)
    {
        foreach (var (held, answer, loses) in new[]
                 {
                     (false, false, true), (true, false, false), (false, true, false), (true, true, true),
                 })
        {
            using var game = Seats(seats);
            var you = game.Alice;
            var opponent = game.Players[^1];
            var source = (Permanent)game.Place(you, "Scourge of Numai");
            new WatchedCreatureFixtures.Creature(Type: CardSubtype.Ogre).Place(game, opponent);
            var ogre = held ? new WatchedCreatureFixtures.Creature(Type: CardSubtype.Ogre).Place(game, you) : null;
            var life = you.LifeTotal;
            game.SetTurn(opponent);
            await game.BeginStepAsync(StepStateType.Upkeep);
            Assert.Equal(life, you.LifeTotal);

            var fired = false;
            game.SetTurn(you);
            game.Script(you).QueuePriorityAt(StepStateType.Upkeep, _ =>
            {
                fired = HasFired(game, source);
                if (answer && ogre is null) new WatchedCreatureFixtures.Creature(Type: CardSubtype.Ogre).Place(game, you);
                else if (answer) game.Leave(ogre!, ZoneType.Exile);
                return PriorityAction.Pass;
            });
            await game.BeginStepAsync(StepStateType.Upkeep);
            Assert.True(fired);
            Assert.Equal(life - (loses ? 2 : 0), you.LifeTotal);
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates("Kirk, Commanding Officer", 1)]
    [Validates("Kirk, Commanding Officer", 2)]
    public async Task KirkExilesACardForThisTurnAndCanBeSacrificed(int seats)
    {
        foreach (var plays in new[] { true, false })
        {
            using var game = Seats(seats);
            var you = game.Alice;
            var opponent = game.Players[^1];
            var kirk = (Permanent)game.Place(you, "Kirk, Commanding Officer");
            var reserve = new WatchedCreatureFixtures.Creature(Power: 7 - kirk.GetEffectivePower()).Place(game, you);
            var top = game.Place(you, "Memnite", ZoneType.Library);
            you.Zones.Library.RemoveCard(top);
            you.Zones.Library.InsertCardAt(0, top);

            await Declare(game, you, (kirk, opponent));
            Assert.False(HasFired(game, kirk));
            new WatchedCreatureFixtures.Creature(Power: 1).Place(game, you);
            kirk.Untap();
            await Declare(game, you, (kirk, opponent));
            game.Leave(reserve, ZoneType.Exile);
            await game.ResolveAsync();
            Assert.Equal(ZoneType.Exile, top.Zone);

            if (plays)
            {
                game.SetTurn(you, StepStateType.PostCombatMain);
                Assert.True(await game.CastAsync(you, top), CastRefusals(game));
                await game.ResolveAsync();
                Assert.Equal(ZoneType.Battlefield, top.Zone);
            }
            else
            {
                await game.RunTurnAsync(opponent, 2);
                game.SetTurn(you, turn: 3);
                Assert.False(await game.CastAsync(you, top));
                Assert.Equal(ZoneType.Exile, top.Zone);
            }

            game.SetTurn(you, turn: 3);
            var rock = (Permanent)game.Place(opponent, "Sol Ring");
            game.AddMana(you, "{2}");
            Assert.True(await game.ActivateAsync(you, kirk.EffectiveAbilities.OfType<IActivatedAbility>().Single(), rock),
                CastRefusals(game));
            Assert.Equal(ZoneType.Graveyard, kirk.Zone);
            await game.ResolveAsync();
            Assert.Equal(ZoneType.Graveyard, rock.Zone);
        }
    }

    // The printed reminder: she must survive the damage to get the counters (CR 704.5g).
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates("Venus, Torn Between Worlds", 1)]
    public async Task VenusGrowsOnlyIfSheSurvivesTheDamage(int seats)
    {
        foreach (var damage in new[] { 2, 5 })
        {
            using var game = Seats(seats);
            var you = game.Alice;
            var venus = (Permanent)game.Place(you, "Venus, Torn Between Worlds");
            var dealer = Bear(game, game.Players[^1]);
            using (game.Game.EnterScope()) DamageFunnel.Deal(venus, damage, dealer);
            game.CheckStateBasedActions();
            await game.ResolveAsync();
            Assert.Equal(damage == 2 ? ZoneType.Battlefield : ZoneType.Graveyard, venus.Zone);
            Assert.Equal(damage == 2 ? 2 : 0, venus.Counters.Count(CounterType.PlusOnePlusOne));
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates("Venus, Torn Between Worlds", 2)]
    public async Task VenusDrawsForACreatureWithACounterIfBlueIsPaid(int seats)
    {
        foreach (var (yours, counter, pays, draws) in new[]
                 {
                     (true, true, true, 1), (true, true, false, 0), (true, false, true, 0), (false, true, true, 0),
                 })
        {
            using var game = Seats(seats);
            var you = game.Alice;
            var opponent = game.Players[^1];
            game.Place(you, "Venus, Torn Between Worlds");
            game.SetTurn(you);
            var attacker = Bear(game, yours ? you : opponent);
            if (counter) attacker.Counters.Add(CounterType.Charge, 1);
            game.Script(you).QueueYesNo(pays);
            game.AddMana(you, "{U}");
            var hand = you.Zones.Hand.Count;
            using (game.Game.EnterScope()) DamageFunnel.Deal(yours ? opponent : you, 2, attacker, combat: true);
            await game.ResolveAsync();
            Assert.Equal(hand + draws, you.Zones.Hand.Count);
        }
    }
}
