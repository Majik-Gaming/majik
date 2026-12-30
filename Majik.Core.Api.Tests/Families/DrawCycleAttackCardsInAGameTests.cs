using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Costs;
using Majik.Core.Events;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The cards whose triggers watch draws, damage, cycling and attacks, at the corners their lines meet
/// (CR 120.3, 603.2, 603.10a, 608.2b, 701.43, 702.29).</summary>
public sealed class DrawCycleAttackCardsInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task Curiosity_SimultaneousDamageToTwoOpponentsDrawsTwice(int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: Math.Max(seats, 3));
        var you = game.Alice;
        var host = (Permanent)game.Place(you, "Grizzly Bears");
        ((Permanent)game.Place(you, "Curiosity")).AttachTo(host);
        game.SetTurn(you);
        var hand = you.Zones.Hand.Count;
        game.Script(you).QueueYesNo(true);
        game.Script(you).QueueYesNo(true);

        using (game.Game.EnterScope())
        using (Fx.ChangeTogether(game.Services.Effects))
        {
            Fx.DealDamageFrom(host, game.Bob, 1);
            Fx.DealDamageFrom(host, game.Carol, 1);
        }
        await game.ResolveAsync();

        Assert.Equal(hand + 2, you.Zones.Hand.Count);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task Curiosity_TramplingAttackerThatDiesStillDraws(int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        var host = (Creature)game.Place(you, "Colossal Dreadmaw");
        ((Permanent)game.Place(you, "Curiosity")).AttachTo(host);
        var rats = (Creature)game.Place(game.Bob, "Typhoid Rats");
        host.ClearSummoningSickness();
        game.SetTurn(you);
        // Read after the draw step, whose card is not the Curiosity's.
        var hand = 0;
        game.Script(you).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            hand = you.Zones.Hand.Count;
            return PriorityAction.Pass;
        });
        game.Script(you).QueueAttackers(new CombatPlan([new AttackerDeclaration(host, game.Bob)]));
        game.Script(game.Bob).QueueBlockers(new BlockPlan([new(rats, host)]));
        game.Script(you).QueueCombatDamage(1, 5);
        game.Script(you).QueueYesNo(true);

        await game.RunTurnAsync(you);

        Assert.Equal(ZoneType.Graveyard, host.Zone);
        Assert.Equal(15, game.Bob.LifeTotal);
        Assert.Equal(hand + 1, you.Zones.Hand.Count);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task MaskOfMemory_AnEmptyLibraryMayStillBeChosen(int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        var host = (Creature)game.Place(you, "Grizzly Bears");
        ((Permanent)game.Place(you, "Mask of Memory")).AttachTo(host);
        var card = game.Place(you, "Forest", ZoneType.Hand);
        host.ClearSummoningSickness();
        game.SetTurn(you);
        var discards = game.Record<DiscardedEvent>();
        game.Script(you).QueueAttackers(new CombatPlan([new AttackerDeclaration(host, game.Bob)]));
        game.Script(you).QueueYesNo(true);
        // The library runs out after the draw step, so the Mask is what tries to draw from it.
        game.Script(you).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            foreach (var held in you.Zones.Library.GetCards().ToList())
                game.Services.Zones.MoveCard(held, ZoneType.Library, ZoneType.Exile, you);
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(you);

        // The loss comes only after the discard (CR 704.5b, 704.3); at four seats the loser's cards then leave the game.
        Assert.Single(discards, discarded => discarded.Player == you && discarded.Card == card);
        Assert.True(you.HasLost);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task Aurelia_UntapsOnlyYoursAndAddsOneCombatEachTurn(int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        var aurelia = (Creature)game.Place(you, "Aurelia, the Warleader");
        var yours = (Creature)game.Place(you, "Grizzly Bears");
        var theirs = (Creature)game.Place(game.Bob, "Grizzly Bears");
        aurelia.ClearSummoningSickness();
        yours.ClearSummoningSickness();

        // Another creature's attack is none of hers.
        game.Script(you).QueueAttackers(Attack(game, "Grizzly Bears"));
        await game.RunTurnAsync(you);
        Assert.Equal(1, game.Services.TurnState.CombatPhasesThisTurn);

        var looked = false;
        game.Script(you).QueueAttackers(Attack(game, "Aurelia, the Warleader"));
        game.Script(you).QueueAttackers(Attack(game, "Aurelia, the Warleader"));
        // The first priority of the combat has the trigger waiting; the next one comes once it has resolved.
        game.Script(you).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            yours.Tap();
            theirs.Tap();
            aurelia.Tap();
            return PriorityAction.Pass;
        });
        game.Script(you).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            Assert.False(yours.IsTapped);
            Assert.False(aurelia.IsTapped);
            Assert.True(theirs.IsTapped);
            looked = true;
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(you, turn: 4);

        // The added combat's attack is not the first of the turn, so it adds none.
        Assert.True(looked);
        Assert.Equal(2, game.Services.TurnState.CombatPhasesThisTurn);

        game.Script(you).QueueAttackers(Attack(game, "Aurelia, the Warleader"));
        game.Script(you).QueueAttackers(Attack(game, "Aurelia, the Warleader"));

        await game.RunTurnAsync(you, turn: 6);

        Assert.Equal(2, game.Services.TurnState.CombatPhasesThisTurn);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task Aurelia_OneThatReturnsAttacksForTheFirstTimeAgain(int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        var aurelia = (Creature)game.Place(you, "Aurelia, the Warleader");
        var shift = game.Place(you, "Cloudshift", ZoneType.Hand);
        aurelia.ClearSummoningSickness();
        game.SetTurn(you);
        game.Script(you).QueueAttackers(Attack(game, "Aurelia, the Warleader"));
        game.Script(you).QueueAttackers(Attack(game, "Aurelia, the Warleader"));
        game.Script(you).QueueAttackers(Attack(game, "Aurelia, the Warleader"));
        game.Script(you).QueuePriorityAt(StepStateType.EndOfCombat, _ =>
        {
            KeywordLines.Give(game, you, "W");
            game.Script(you).QueueTargets([aurelia]);
            return new PriorityAction.CastSpell(shift, []);
        });

        await game.RunTurnAsync(you);

        // The first object attacks, the returned one attacks in the combat that was booked, and once more in its own.
        Assert.Equal(3, game.Services.TurnState.CombatPhasesThisTurn);
        Assert.Equal(20 - 3 * 3, game.Bob.LifeTotal);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task CombatCelebrant_TwoOfThemGiveThreeCombatsAndEachIsExertedOnce(int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        var first = (Creature)game.Place(you, "Combat Celebrant");
        var second = (Creature)game.Place(you, "Combat Celebrant");
        first.ClearSummoningSickness();
        second.ClearSummoningSickness();
        game.SetTurn(you);
        game.Script(you).QueueAttackers(new CombatPlan([new AttackerDeclaration(first, game.Bob)]));
        game.Script(you).QueueYesNo(true);
        game.Script(you).QueueAttackers(new CombatPlan([new AttackerDeclaration(second, game.Bob)]));
        game.Script(you).QueueYesNo(true);
        game.Script(you).QueueAttackers(new CombatPlan([new AttackerDeclaration(first, game.Bob)]));
        var combatsBeforeMain = 0;
        game.Script(you).QueuePriorityAt(StepStateType.PostCombatMain, _ =>
        {
            combatsBeforeMain = game.Services.TurnState.CombatPhasesThisTurn;
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(you);

        Assert.Equal(3, combatsBeforeMain);
        Assert.Equal(20 - 3 * 4, game.Bob.LifeTotal);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task Glorybringer_WithNoLegalTargetIsExertedAllTheSame(int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        var dragon = (Creature)game.Place(you, "Glorybringer");
        var other = (Creature)game.Place(game.Bob, "Shivan Dragon");
        dragon.ClearSummoningSickness();
        game.SetTurn(you);
        game.Script(you).QueueAttackers(new CombatPlan([new AttackerDeclaration(dragon, game.Bob)]));
        game.Script(you).QueueYesNo(true);

        await game.RunTurnAsync(you);
        Assert.Equal(0, other.Damage);
        await game.RunTurnAsync(game.Bob, 3);
        await game.RunTurnAsync(you, 4 + seats);

        Assert.True(dragon.IsTapped);
    }

    // CR 603.3d: with nothing its linked ability can aim at, a bot keeps the untap.
    [Theory]
    [InlineData(2, "Grizzly Bears", true)]
    [InlineData(4, "Grizzly Bears", true)]
    [InlineData(2, "Shivan Dragon", false)]
    [InlineData(4, "Shivan Dragon", false)]
    public async Task Glorybringer_ABotExertsItOnlyForATarget(int seats, string theirs, bool exerts)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        var dragon = (Creature)game.Place(you, "Glorybringer");
        ((Permanent)game.Place(game.Bob, theirs)).Tap();
        dragon.ClearSummoningSickness();
        game.SetAgent(you, new HeuristicBotAgent());
        var actions = game.Record<KeywordActionEvent>();

        await game.RunTurnAsync(you);

        Assert.Equal(4, game.Players.Sum(player => 20 - player.LifeTotal));
        Assert.Equal(exerts, actions.Any(action => action.Action == KeywordActionFamilies.Exert));
    }

    // CR 701.43a: the exert holds for the untap step of the player who exerted it, so its owner untaps it.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task Glorybringer_BorrowedAndExertedUntapsForItsOwner(int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var dragon = (Creature)game.Place(game.Alice, "Glorybringer");
        var steal = game.Place(game.Bob, "Act of Treason", ZoneType.Hand);
        game.SetTurn(game.Bob);
        game.Script(game.Bob).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            KeywordLines.Give(game, game.Bob, "2R");
            game.Script(game.Bob).QueueTargets([dragon]);
            return new PriorityAction.CastSpell(steal, []);
        });
        game.Script(game.Bob).QueueAttackers(new CombatPlan([new AttackerDeclaration(dragon, game.Alice)]));
        game.Script(game.Bob).QueueYesNo(true);

        await game.RunTurnAsync(game.Bob);
        Assert.True(dragon.IsTapped);
        await game.RunTurnAsync(game.Alice, 3);

        Assert.False(dragon.IsTapped);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task LightningRift_CyclingAndTypecyclingByAnyPlayerMayBePaidFor(int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        game.Place(you, "Lightning Rift");
        // One in the graveyard watches nothing (CR 113.6).
        game.Place(you, "Lightning Rift", ZoneType.Graveyard);
        game.SetTurn(you);

        foreach (var (actor, name, mana) in new[] { (you, "Barren Moor", "B"), (you, "Ash Barrens", "C"), (game.Bob, "Barren Moor", "B") })
        {
            game.Script(you).QueueTargets([game.Bob]);
            game.Script(you).QueueYesNo(true);
            KeywordLines.Give(game, you, "C");
            await Cycle(game, actor, name, mana);
            await game.ResolveAsync();
            Assert.Equal(0, you.ManaPool.Total);
        }

        Assert.Equal(20 - 3 * 2, game.Bob.LifeTotal);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task LightningRift_ATargetGoneBeforeThePaymentCostsNothing(int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        game.Place(you, "Lightning Rift");
        var bear = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        game.SetTurn(you);
        game.Script(you).QueueTargets([bear]);
        KeywordLines.Give(game, you, "C");

        await Cycle(game, you, "Barren Moor", "B");
        // The ability is on the stack with its target before the payment is asked.
        game.Script(you).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            game.Services.Zones.MoveCard(bear, ZoneType.Battlefield, ZoneType.Hand, game.Bob);
            return PriorityAction.Pass;
        });
        await game.ResolveAsync();

        Assert.Equal(1, you.ManaPool.Total);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task FaerieMastermind_TwoDrawOnTheSecondCardAndNoChainFollows(int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        var first = (Permanent)game.Place(you, "Faerie Mastermind");
        game.Place(you, "Faerie Mastermind");
        game.SetTurn(you);
        var hand = you.Zones.Hand.Count;

        for (var draws = 0; draws < 2; draws++)
        {
            KeywordLines.Give(game, you, "3U");
            Assert.True(await game.ActivateAsync(you, Assert.Single(first.Abilities.OfType<ActivatedAbility>())));
            await game.ResolveAsync();
        }

        // Two of your own, and one from each Mastermind for each opponent's second card.
        Assert.Equal(hand + 2 + 2 * (game.Players.Count() - 1), you.Zones.Hand.Count);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task OrcishBowmasters_ATargetGoneMeansNoDamageAndNoArmy(int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        game.Place(you, "Orcish Bowmasters");
        var bear = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        game.SetTurn(game.Bob, StepStateType.Upkeep);
        game.Script(you).QueueTargets([bear]);
        game.Script(you).QueuePriorityAt(StepStateType.Upkeep, _ =>
        {
            game.Services.Zones.MoveCard(bear, ZoneType.Battlefield, ZoneType.Hand, game.Bob);
            return PriorityAction.Pass;
        });
        using (game.Game.EnterScope()) Fx.DrawCardsForTests(game.Bob, 1);
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Hand, bear.Zone);

        Assert.DoesNotContain(you.Zones.Battlefield.GetCards().OfType<Permanent>(),
            permanent => permanent.HasSubtype(CardSubtype.Army));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task MindlessConscription_CountsYourThirdCardOnceATurn(int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        game.SetTurn(you);
        await game.EnterAsync(you, "Mindless Conscription");
        await game.ResolveAsync();
        var army = Assert.Single(you.Zones.Battlefield.GetCards().OfType<Creature>());

        foreach (var (player, count, power) in new[] { (you, 2, 3), (you, 1, 6), (you, 3, 6), (game.Bob, 3, 6) })
        {
            using (game.Game.EnterScope()) Fx.DrawCardsForTests(player, count);
            await game.ResolveAsync();
            Assert.Equal(power, army.GetPower());
        }
    }

    // CR 603.4: another Zombie is asked for as it enters and again as the ability resolves.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task LamplighterOfSelhoff_NeedsAnotherZombieBothTimes(int seats)
    {
        const string name = "Lamplighter of Selhoff";
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        game.SetTurn(you);
        var first = await game.EnterAsync(you, name);
        await game.ResolveAsync();
        Assert.Equal(0, you.Zones.Graveyard.Count);

        game.Script(you).QueueYesNo(true);
        var second = await game.EnterAsync(you, name);
        await game.ResolveAsync();
        Assert.Equal(1, you.Zones.Graveyard.Count);

        game.Script(you).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            foreach (var zombie in new[] { first, second })
                game.Services.Zones.MoveCard(zombie, ZoneType.Battlefield, ZoneType.Exile, you);
            return PriorityAction.Pass;
        });
        await game.EnterAsync(you, name);
        await game.ResolveAsync();
        Assert.Equal(1, you.Zones.Graveyard.Count);
    }

    // Near misses: another creature, damage to a creature, your own life, and a card that is attached to nothing.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task CuriosityAndMask_OtherDamageDrawsNothing(int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        var host = (Creature)game.Place(you, "Grizzly Bears");
        var other = (Creature)game.Place(you, "Grizzly Bears");
        var wall = (Creature)game.Place(game.Bob, "Wall of Stone");
        ((Permanent)game.Place(you, "Curiosity")).AttachTo(host);
        ((Permanent)game.Place(you, "Mask of Memory")).AttachTo(host);
        game.Place(you, "Mask of Memory");
        game.SetTurn(you);
        var hand = you.Zones.Hand.Count;

        using (game.Game.EnterScope())
        {
            Fx.DealDamageFrom(other, game.Bob, 1);
            Fx.DealDamageFrom(host, wall, 1);
            Fx.DealDamageFrom(host, you, 1);
        }
        await game.ResolveAsync();

        Assert.Equal(hand, you.Zones.Hand.Count);
        Assert.Empty(game.Services.Stack.GetAll());
    }

    // CR 109.5: "you" and "an opponent" are those of Curiosity's controller, not of the creature's.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task Curiosity_OnAnOpponentsCreatureWatchesYourOpponents(int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        var theirs = (Creature)game.Place(game.Bob, "Grizzly Bears");
        ((Permanent)game.Place(you, "Curiosity")).AttachTo(theirs);
        game.SetTurn(game.Bob);
        var hand = you.Zones.Hand.Count;
        var bobs = game.Bob.Zones.Hand.Count;

        using (game.Game.EnterScope()) Fx.DealDamageFrom(theirs, you, 1);
        await game.ResolveAsync();
        Assert.Equal(hand, you.Zones.Hand.Count);

        game.Script(you).QueueYesNo(true);
        using (game.Game.EnterScope()) Fx.DealDamageFrom(theirs, game.Bob, 1);
        await game.ResolveAsync();
        Assert.Equal(hand + 1, you.Zones.Hand.Count);
        Assert.Equal(bobs, game.Bob.Zones.Hand.Count);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task OrcishBowmasters_EnteringHitsACreatureAndAnArmyYouHaveBecomesAnOrc(int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        var archer = game.Place(you, "Orcish Bowmasters", ZoneType.Hand);
        var wall = (Creature)game.Place(game.Bob, "Wall of Stone");
        var army = (Creature)game.Place(you, "Grizzly Bears");
        army.AddSubtype(CardSubtype.Army);
        game.SetTurn(you);
        game.Script(you).QueueTargets([wall]);
        KeywordLines.Give(game, you, "1B");

        Assert.True(await game.CastAsync(you, archer));
        await game.ResolveAsync();

        Assert.Equal(1, wall.Damage);
        using (game.Game.EnterScope()) Assert.True(CurrentCharacteristics.HasSubtype(army, CardSubtype.Orc));
        Assert.Equal(3, army.GetPower());
    }

    private static Func<IReadOnlyList<Permanent>, CombatPlan> Attack(TestGame game, string name) => eligible =>
        new([.. eligible.Where(attacker => attacker.Name == name)
            .Select(attacker => new AttackerDeclaration(attacker, game.Bob))]);

    private static async Task Cycle(TestGame game, Player player, string name, string mana)
    {
        var card = game.Place(player, name, ZoneType.Hand);
        KeywordLines.Give(game, player, mana);
        var cycling = Assert.Single(card.Abilities.OfType<ActivatedAbility>(),
            ability => ability.Costs.OfType<DiscardSelfCost>().Any(cost => cost.Cycling));
        Assert.True(await game.ActivateAsync(player, cycling));
    }
}
