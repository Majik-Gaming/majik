using Majik.Core.Abilities;
using Majik.Core.Api.Tests.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Api.Tests.WholeCards;

public sealed class CountedAmountReleaseDepartureTests
{
    [Theory]
    [InlineData(2, 6, 27)]
    [InlineData(4, 6, 27)]
    [InlineData(2, -3, 20)]
    [InlineData(4, -3, 20)]
    public async Task GristlebackAndShepherdUseThePowerAtSacrificeAndZombiesAtResolution(int seats, int basePower, int lifeAfterSacrifice)
    {
        using var game = CountedAmountReleaseSpellTests.NewGame(seats);
        var you = game.Alice;
        var foe = game.Players[^1];
        var attacker = (Permanent)game.Place(you, "Goblin Guide");
        game.Script(you).QueueAttackers(new CombatPlan([new(attacker, foe)]));
        var boarCard = game.Place(you, "Gristleback", ZoneType.Hand);
        game.Script(you).QueuePriorityAt(StepStateType.PostCombatMain, _ =>
        {
            game.AddMana(you, "2G");
            return new PriorityAction.CastSpell(boarCard, []);
        });
        await game.RunTurnAsync(you);
        var boar = Assert.IsAssignableFrom<Permanent>(boarCard);
        Assert.Equal(ZoneType.Battlefield, boar.Zone);
        Assert.Equal(3, boar.GetEffectivePower());
        game.Services.Effects.Register(PtEffects.BecomesPt(boar, basePower, 2));
        Assert.True(await game.ActivateAsync(you, Assert.Single(boar.Abilities.OfType<IActivatedAbility>())));
        Assert.Equal(ZoneType.Graveyard, boar.Zone);
        await game.ResolveAsync();
        Assert.Equal(lifeAfterSacrifice, you.LifeTotal); // CR 107.1b: a negative power gives zero life.

        game.SetTurn(you, turn: 2);
        var shepherd = (Permanent)game.Place(you, "Shepherd of Rot");
        shepherd.ClearSummoningSickness();
        var otherZombie = game.Place(you, "Walking Corpse");
        game.Place(foe, "Walking Corpse");
        var lives = game.Players.Select(player => player.LifeTotal).ToArray();
        Assert.True(await game.ActivateAsync(you, Assert.Single(shepherd.Abilities.OfType<IActivatedAbility>())));
        game.Leave(otherZombie, ZoneType.Exile);
        await game.ResolveAsync();
        Assert.Equal(lives.Select(life => life - 2), game.Players.Select(player => player.LifeTotal));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task GregorDrawsForHisNewPowerAfterCombatDamage(int seats)
    {
        using var game = CountedAmountReleaseSpellTests.NewGame(seats);
        var you = game.Alice;
        var foe = game.Players[^1];
        var gregor = (Permanent)game.Place(you, "Gregor, Shrewd Magistrate");
        game.Script(you).QueueAttackers(new CombatPlan([new(gregor, foe)]));
        game.Script(you).QueuePriorityAt(StepStateType.CombatDamage, _ =>
        {
            game.Services.Effects.Register(PtEffects.BecomesPt(gregor, 4, 3));
            return PriorityAction.Pass;
        });
        var draws = game.Record<CardDrawnEvent>();
        await game.RunTurnAsync(you);
        Assert.Equal(19, foe.LifeTotal);
        Assert.Equal(4, draws.Count(draw => draw.Player == you && !draw.FirstOfDrawStep));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task MarionetteCanFabricateCountersOrServosAndReadsItsLastPowerWhenBothDie(int seats)
    {
        using var game = CountedAmountReleaseSpellTests.NewGame(seats);
        var you = game.Alice;
        var foe = game.Players[^1];
        game.Script(you).QueueYesNo(true);
        var master = (Permanent)await game.EnterAsync(you, "Marionette Master");
        await game.ResolveAsync();
        Assert.Equal(3, master.Counters.Count(CounterType.PlusOnePlusOne));

        game.Script(you).QueueTargets([foe]);
        var artifact = game.Place(you, "Ornithopter");
        game.Leave(artifact, ZoneType.Graveyard);
        game.Services.Effects.Register(PtEffects.BecomesPt(master, 3, 3));
        await game.ResolveAsync();
        Assert.Equal(14, foe.LifeTotal);

        game.Script(you).QueueTargets([foe]);
        artifact = game.Place(you, "Ornithopter");
        using (game.Game.EnterScope())
        {
            var context = ResolutionContext.For(you, null, game.Context(you), chosenTargets: null);
            await game.Services.Zones.MoveCardsToAsync(
                [new ZoneMove(artifact, ZoneType.Graveyard), new ZoneMove(master, ZoneType.Graveyard)], context);
        }
        await game.ResolveAsync();
        Assert.Equal(8, foe.LifeTotal);

        master = (Permanent)await game.EnterAsync(you, "Marionette Master");
        game.Leave(master, ZoneType.Exile);
        await game.ResolveAsync();
        Assert.Equal(3, you.Zones.Battlefield.CardsView.Count(card => card.HasSubtype(CardSubtype.Servo)));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task PupAndPaladinUseTheirLastBodiesAndPaladinRemembersBeforeItWasPresent(int seats)
    {
        using var game = CountedAmountReleaseSpellTests.NewGame(seats);
        var you = game.Alice;
        var foe = game.Players[^1];
        var pup = (Permanent)game.Place(you, "Packsong Pup");
        game.Place(foe, "Young Wolf");
        await game.BeginStepAsync(StepStateType.BeginningOfCombat);
        Assert.Equal(0, pup.Counters.Count(CounterType.PlusOnePlusOne));
        game.SetTurn(you, turn: 2);
        game.Place(you, "Young Wolf");
        await game.BeginStepAsync(StepStateType.BeginningOfCombat);
        Assert.Equal(1, pup.Counters.Count(CounterType.PlusOnePlusOne));
        game.Services.Effects.Register(PtEffects.BecomesPt(pup, 5, 2));
        game.Leave(pup, ZoneType.Graveyard);
        await game.ResolveAsync();
        Assert.Equal(26, you.LifeTotal);

        game.Script(foe).QueuePriorityAt(StepStateType.End, _ =>
        {
            you.LoseLife(1);
            game.Place(you, "Paladin of Atonement");
            return PriorityAction.Pass;
        });
        await game.RunTurnAsync(foe, 3);
        await game.RunTurnAsync(game.Bob, 4);
        var paladin = Assert.Single(you.Zones.Battlefield.CardsView.OfType<Permanent>(), card => card.Name == "Paladin of Atonement");
        Assert.Equal(1, paladin.Counters.Count(CounterType.PlusOnePlusOne));
        game.Services.Effects.Register(PtEffects.BecomesPt(paladin, 2, 6));
        game.Leave(paladin, ZoneType.Graveyard);
        await game.ResolveAsync();
        Assert.Equal(32, you.LifeTotal);
    }

    [Theory]
    [InlineData(2, ZoneType.Exile)]
    [InlineData(4, ZoneType.Hand)]
    public async Task TheGuestMakesOneFoodPerDefenderAndUsesItsLastPowerWhenItLeaves(int seats, ZoneType destination)
    {
        using var game = CountedAmountReleaseSpellTests.NewGame(seats);
        var you = game.Alice;
        var foe = game.Players[^1];
        var guest = (Permanent)game.Place(you, "Rapacious Guest");
        var first = (Permanent)game.Place(you, "Grizzly Bears");
        var second = (Permanent)game.Place(you, "Grizzly Bears");
        game.Script(you).QueueAttackers(new CombatPlan([new(guest, game.Bob), new(first, game.Bob), new(second, foe)]));
        await game.RunTurnAsync(you);
        var foods = you.Zones.Battlefield.CardsView.OfType<Permanent>().Where(card => card.HasSubtype(CardSubtype.Food)).ToArray();
        Assert.Equal(seats == 2 ? 1 : 2, foods.Length);
        game.SetTurn(you, turn: 2);
        game.AddMana(you, "2");
        Assert.True(await game.ActivateAsync(you, Assert.Single(foods[0].Abilities.OfType<IActivatedAbility>())));
        await game.ResolveAsync();
        Assert.Equal(1, guest.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(23, you.LifeTotal);
        game.Services.Effects.Register(PtEffects.BecomesPt(guest, 5, 2));
        var life = foe.LifeTotal;
        game.Script(you).QueueTargets([foe]);
        game.Leave(guest, destination);
        await game.ResolveAsync();
        Assert.Equal(life - 6, foe.LifeTotal);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheFrightfulFourCountsFirstPerOpponentPerTurnEvenIfTheSpellIsCountered(int seats)
    {
        using var game = CountedAmountReleaseSpellTests.NewGame(seats);
        var you = game.Alice;
        var foe = game.Players[^1];
        game.SetTurn(foe);
        await ScenarioKit.Cast(game, foe, "Sol Ring", "1");
        await game.ResolveAsync();
        game.Place(you, "The Frightful Four");
        await ScenarioKit.Cast(game, foe, "Darksteel Ingot", "3");
        await game.ResolveAsync();
        Assert.Equal(20, foe.LifeTotal);

        await game.RunTurnAsync(foe, turn: 2);
        game.SetTurn(foe, turn: 2);
        await ScenarioKit.Cast(game, foe, "Grizzly Bears", "1G");
        await game.ResolveAsync();
        game.Script(foe).QueueX(4);
        await ScenarioKit.Cast(game, foe, "Blaze", "4R", you);
        var blaze = Assert.Single(game.Services.Stack.OnStack().OfType<Majik.Core.Spells.Spell>());
        await ScenarioKit.Cast(game, you, "Counterspell", "UU", blaze);
        await game.ResolveAsync();
        Assert.Equal(15, foe.LifeTotal); // CR 202.3e: Blaze has mana value 4 + 1 on the stack.
        Assert.Equal(20, you.LifeTotal);
        await ScenarioKit.Cast(game, foe, "Sol Ring", "1");
        await game.ResolveAsync();
        Assert.Equal(15, foe.LifeTotal);

        if (seats == 4)
        {
            await ScenarioKit.Cast(game, game.Bob, "Shock", "R", you);
            await game.ResolveAsync();
            Assert.Equal(19, game.Bob.LifeTotal);
            Assert.Equal(18, you.LifeTotal);
        }
    }
}
