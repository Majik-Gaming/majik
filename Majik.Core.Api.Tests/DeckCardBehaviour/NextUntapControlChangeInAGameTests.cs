using System.Text.Json;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Keywords;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

[Trait("Category", "DeckCardBehaviour")]
public sealed class NextUntapControlChangeInAGameTests
{
    private static TestGame Table(int seats)
    {
        TestSeat Seat() => new(Deck: [.. Enumerable.Repeat("Island", 12)]);
        return new(alice: Seat(), bob: Seat(), carol: seats == 4 ? Seat() : null, dave: seats == 4 ? Seat() : null,
            playersGame: true);
    }

    // CR 502.3, 611.2a-b. The test supplies the control effect. The Ring is its tapped source.
    private static void Borrow(Game.Game game, Permanent target, Player borrower, Permanent source)
    {
        game.Services.Effects.Register(ControlEffects.GainWhile(target, borrower, source,
            new DurationDef.Conditional(Seq.Of(new DurationCondition(DurationObject.Source, DurationState.Tapped)))));
        Assert.Same(borrower, target.Controller);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task FrostLynxExpiresWhenTheSameUntapReturnsTheCreature(int seats)
    {
        using var game = Table(seats);
        var source = (Permanent)game.Place(game.Alice, "Sol Ring");
        var bears = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        source.Tap();
        Borrow(game.Game, bears, game.Alice, source);
        game.SetTurn(game.Bob);
        game.Script(game.Bob).QueueTargets([bears]);
        await game.EnterAsync(game.Bob, "Frost Lynx");
        await game.ResolveAsync();
        Assert.True(bears.IsTapped);

        var fork = SandboxGame.From(game.Players, new GameRandom(502), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, game.Services.Cards);
        bool forkTapped;
        using (fork.Driver.Open())
        {
            var copy = (Permanent)fork.State.CardMap[bears.InstanceId];
            var bob = fork.State.PlayerFor(game.Bob);
            await fork.Driver.RunTurnAsync(fork.State.PlayerFor(game.Alice), 2);
            Assert.True(copy.IsTapped);
            Assert.Same(bob, copy.Controller);
            await fork.Driver.RunTurnAsync(bob, 3);
            forkTapped = copy.IsTapped;
        }

        Assert.True(source.IsTapped);
        Assert.Same(game.Alice, bears.Controller);
        // The controller changes before the Ring's untap is announced. A
        // separate restriction on Alice's own permanent must still be live.
        var witness = (Permanent)game.Place(game.Alice, "Hill Giant");
        UntapStepRestrictions.TapAndSkipNextUntapStep(witness);
        bool? heldDuringAction = null;
        game.Services.EventBus.Subscribe<PermanentUntappedEvent>(untap =>
        {
            if (untap.Permanent == source)
                heldDuringAction = UntapStepRestrictions.ShouldSkipUntap(witness, game.Alice);
        });
        await game.RunTurnAsync(game.Alice, 2);
        Assert.True(heldDuringAction);
        Assert.False(UntapStepRestrictions.ShouldSkipUntap(witness, game.Alice));
        Assert.False(source.IsTapped);
        Assert.True(bears.IsTapped);
        Assert.Same(game.Bob, bears.Controller);
        await game.RunTurnAsync(game.Bob, 3);
        Assert.Equal((false, false), (bears.IsTapped, forkTapped));
    }

    // CR 614.10. The driver can resume a turn past an omitted step. Stasis's
    // replacement of the step itself is separate work (#5324).
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ATurnWithoutAnUntapStepConsumesNothing(int seats)
    {
        using var game = Table(seats);
        var bears = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        UntapStepRestrictions.TapAndSkipNextUntapStep(bears);
        var fork = SandboxGame.From(game.Players, new GameRandom(502), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, game.Services.Cards);
        using (fork.Driver.Open())
        {
            var alice = fork.State.PlayerFor(game.Alice);
            var copy = (Permanent)fork.State.CardMap[bears.InstanceId];
            await fork.ResumeAsync(PhaseStateType.PreCombatMain, alice, turnNumber: 1, maxTurns: 1);
            await fork.Driver.RunTurnAsync(alice, seats + 1);
            Assert.True(copy.IsTapped);
            await fork.Driver.RunTurnAsync(alice, 2 * seats + 1);
            Assert.False(copy.IsTapped);
        }

        var steps = game.Record<StepStartedEvent>();
        await game.PlayOnAsync(game.Alice, turn: 1, lastTurn: 1);
        Assert.DoesNotContain(steps, step => step.StepType == StepStateType.Untap);
        await game.RunTurnAsync(game.Alice, seats + 1);
        Assert.True(bears.IsTapped);
        await game.RunTurnAsync(game.Alice, 2 * seats + 1);
        Assert.False(bears.IsTapped);
    }

    // The same position is played through the real turn driver in a fork, the
    // facade, and a replay of the saved commands. The Ring's untap ends both
    // loans at once. The reverse loan must still cost Alice her next untap.
    private static LiveTable Position(int seats)
    {
        var alice = new Seat(Battlefield: ["Sol Ring", "Hill Giant", "Giant Spider", "Gray Ogre", "Craw Wurm", "Runeclaw Bear"]);
        var bob = new Seat(Battlefield: ["Grizzly Bears", "Walking Corpse"]);
        var table = seats == 2 ? LiveTable.Create(alice, bob) : LiveTable.Create(alice, bob, new Seat(), new Seat());
        table.KeepOpeningHands = true;
        var game = table.Facade.Game;
        using var scope = game.EnterScope();
        Permanent Card(Player p, string name) => (Permanent)table.In(p, ZoneType.Battlefield, name);
        var ring = Card(table.Alice, "Sol Ring");
        var returning = Card(table.Alice, "Hill Giant");
        var twice = Card(table.Bob, "Grizzly Bears");
        var exerted = Card(table.Bob, "Walking Corpse");
        Assert.True(ExertAction.Exert(exerted, table.Bob));
        ring.Tap();
        Borrow(game, returning, table.Bob, ring);
        Borrow(game, twice, table.Alice, ring);
        Borrow(game, exerted, table.Alice, ring);
        UntapStepRestrictions.TapAndSkipNextUntapStep(returning);
        UntapStepRestrictions.TapAndSkipNextUntapStep(twice);
        UntapStepRestrictions.SkipItsControllersNextUntapStep(twice);
        exerted.Tap();
        Assert.True(ExertAction.Exert(exerted, table.Alice)); // CR 701.43a

        var earlier = Card(table.Alice, "Giant Spider");
        UntapStepRestrictions.TapAndSkipNextUntapStep(earlier);
        game.Services.Effects.Register(ControlEffects.Gain(earlier, table.Bob));

        var returned = Card(table.Alice, "Gray Ogre");
        UntapStepRestrictions.TapAndSkipNextUntapStep(returned);
        var before = returned.Ref;
        game.Services.Zones.MoveCard(returned, ZoneType.Battlefield, ZoneType.Exile);
        game.Services.Zones.MoveCard(returned, ZoneType.Exile, ZoneType.Battlefield, table.Alice, entersTapped: true);
        Assert.NotEqual(before, returned.Ref); // CR 400.7

        Card(table.Alice, "Craw Wurm").Tap();
        UntapStepRestrictions.TapAndSkipNextUntapStep(Card(table.Alice, "Runeclaw Bear"));
        DuringUntap(game);
        return table;
    }

    private static Permanent On(Player player, string name) =>
        player.Zones.Battlefield.GetCards().OfType<Permanent>().Single(p => p.Name == name);

    // Inject new effects at both boundaries. A restriction made after the step
    // began cannot hold or expire in that step (CR 502.3, 502.4, 611.2a).
    private static void DuringUntap(Game.Game game)
    {
        var alice = game.Players[0];
        var ring = On(alice, "Sol Ring");
        var wurm = On(alice, "Craw Wurm");
        var bear = On(alice, "Runeclaw Bear");
        game.Services.EventBus.Subscribe<StepStartedEvent>(step =>
        {
            if (step.StepType == StepStateType.Untap && step.Player == alice && ring.IsTapped)
                UntapStepRestrictions.SkipItsControllersNextUntapStep(wurm);
        });
        game.Services.EventBus.Subscribe<PermanentUntappedEvent>(untap =>
        {
            if (untap.Permanent == ring)
                UntapStepRestrictions.SkipItsControllersNextUntapStep(bear);
        });
    }

    private static void CheckStep(Player alice, Player bob, int turn, int seats)
    {
        Assert.False(On(alice, "Sol Ring").IsTapped);
        Assert.False(On(alice, "Gray Ogre").IsTapped);
        Assert.Equal(turn == 1, On(bob, "Grizzly Bears").IsTapped);
        Assert.Equal(turn < seats + 2, On(bob, "Walking Corpse").IsTapped);
        Assert.Equal(turn < seats + 2, On(bob, "Giant Spider").IsTapped);
        Assert.Equal(turn < 2 * seats + 1, On(alice, "Hill Giant").IsTapped);
        Assert.Equal(turn < 2 * seats + 1, On(alice, "Runeclaw Bear").IsTapped);
        var wurm = On(alice, "Craw Wurm");
        Assert.False(wurm.IsTapped);
        using var scope = alice.Game!.EnterScope();
        Assert.Equal(turn < seats + 1, UntapStepRestrictions.ShouldSkipUntap(wurm, alice));
        if (turn == 1)
        {
            Assert.False(UntapStepRestrictions.ShouldSkipUntap(On(bob, "Walking Corpse"), alice));
            Assert.True(UntapStepRestrictions.ShouldSkipUntap(On(bob, "Walking Corpse"), bob));
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task EachRestrictionEndsWithItsOwnStepInTheGameForkAndReplay(int seats)
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(502));
        var table = Position(seats);
        using var game = table.Facade;
        var fork = SandboxGame.From(game.Seats, new GameRandom(502), _ => new ScriptedAgent { PlainAnswers = true },
            game.LiveStack, game.Services.TurnState, game.Services.Cards);
        int[] turns = [1, 2, seats + 1, seats + 2, 2 * seats + 1];
        using (fork.Driver.Open())
        {
            DuringUntap(fork.Game);
            var alice = fork.State.PlayerFor(game.Alice);
            var bob = fork.State.PlayerFor(game.Bob);
            foreach (var turn in turns)
            {
                await fork.Driver.RunTurnAsync(turn % seats == 1 ? alice : bob, turn);
                CheckStep(alice, bob, turn, seats);
            }
        }

        var saved = new Dictionary<int, GameSnapshot>();
        table.Observe = p =>
        {
            var turn = game.CurrentTurn;
            if (!turns.Contains(turn) || saved.ContainsKey(turn) || !p.ExpectedKinds.Contains(nameof(PassPriorityCommand))) return;
            CheckStep(game.Alice, game.Bob, turn, seats);
            saved.Add(turn, game.SaveSnapshot());
        };
        await table.RunAsync(_ => null, maxTurns: turns[^1]);
        Assert.Empty(table.Problems);
        Assert.Equal(turns, saved.Keys);
        foreach (var turn in turns)
        {
            using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(502));
            var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(saved[turn]))!;
            using var replay = await GameFacade.FromSnapshot(snapshot, () => Position(seats).Facade).WaitAsync(HangGuard.Bound);
            CheckStep(replay.Alice, replay.Bob, turn, seats);
            if (turn != 1) continue;

            // Resuming after the untap action runs no untap step of its own.
            // The Giant came back during the action and is still owed a step.
            var resumed = SandboxGame.From(replay.Seats, new GameRandom(502), _ => new ScriptedAgent { PlainAnswers = true },
                replay.LiveStack, replay.Services.TurnState, replay.Services.Cards);
            using var scope = resumed.Driver.Open();
            var alice = resumed.State.PlayerFor(replay.Alice);
            await resumed.ResumeAsync(PhaseStateType.PreCombatMain, alice, turnNumber: 1, maxTurns: 1);
            await resumed.Driver.RunTurnAsync(alice, seats + 1);
            Assert.True(On(alice, "Hill Giant").IsTapped);
            await resumed.Driver.RunTurnAsync(alice, 2 * seats + 1);
            Assert.False(On(alice, "Hill Giant").IsTapped);
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task WallOfFrostAndFrostwalkBastionHoldEachOtherForOneStep(int seats)
    {
        using var game = Table(seats);
        var bastion = (Permanent)game.Place(game.Alice, "Frostwalk Bastion", ZoneType.Hand);
        var wall = (Permanent)game.Place(game.Bob, "Wall of Frost", ZoneType.Hand);
        Assert.True(CardImplementation.IsPlayable(bastion, out var landReason), landReason);
        Assert.True(CardImplementation.IsPlayable(wall, out var wallReason), wallReason);
        Assert.True(await game.ActAsync(game.Alice, new PriorityAction.PlayLand(bastion)));
        var mana = Assert.Single(bastion.Abilities.OfType<ManaAbility>());
        Assert.True(await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(bastion, mana)));
        Assert.Equal(1, game.Alice.ManaPool.Counts.Colorless);
        Assert.True(bastion.IsTapped);

        game.SetTurn(game.Bob, turn: 2);
        game.AddMana(game.Bob, "1UU");
        Assert.True(await game.CastAsync(game.Bob, wall));
        await game.ResolveAsync();
        Assert.True(CombatAbilities.HasDefender(wall));
        Assert.False(BlockLegality.CanAttack(wall, out _));

        var snow = game.Place(game.Alice, "Snow-Covered Island");
        var island = game.Place(game.Alice, "Island");
        game.Script(game.Alice).QueueManaFrom(snow, island);
        game.Script(game.Alice).QueuePriority(new PriorityAction.ActivateAbility(
            bastion.Abilities.OfType<IActivatedAbility>().Single(a => a is not IManaAbility), []));
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(bastion, game.Bob)]));
        game.Script(game.Bob).QueueBlockers(new BlockPlan([new(wall, bastion)]));
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            Assert.True(CurrentCharacteristics.HasType(bastion, CardType.Land));
            Assert.True(CurrentCharacteristics.HasType(bastion, CardType.Artifact));
            Assert.True(CurrentCharacteristics.HasSubtype(bastion, CardSubtype.Construct));
            Assert.Equal((2, 3), (bastion.GetEffectivePower(), bastion.GetEffectiveToughness()));
            return PriorityAction.Pass;
        });
        await game.RunTurnAsync(game.Alice, seats + 1);
        Assert.True(wall.IsTapped);
        Assert.True(bastion.IsTapped);
        Assert.False(CurrentCharacteristics.HasType(bastion, CardType.Creature));
        await game.RunTurnAsync(game.Bob, seats + 2);
        Assert.True(wall.IsTapped);
        await game.RunTurnAsync(game.Alice, 2 * seats + 1);
        Assert.True(bastion.IsTapped);
        await game.RunTurnAsync(game.Bob, 2 * seats + 2);
        Assert.False(wall.IsTapped);
        await game.RunTurnAsync(game.Alice, 3 * seats + 1);
        Assert.False(bastion.IsTapped);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task FrostwalkBastionCanBeCounteredBeforeItTapsAnAnimatedLand(int seats)
    {
        using var game = Table(seats);
        var attacker = (Permanent)game.Place(game.Alice, "Frostwalk Bastion");
        var blocker = (Permanent)game.Place(game.Bob, "Frostwalk Bastion");
        attacker.ClearSummoningSickness();
        foreach (var player in new[] { game.Alice, game.Bob })
        {
            var snow = game.Place(player, "Snow-Covered Island");
            var island = game.Place(player, "Island");
            game.Script(player).QueueManaFrom(snow, island);
        }

        game.Place(game.Bob, "Island");
        var stifle = game.Place(game.Bob, "Stifle", ZoneType.Hand);
        PriorityAction Animate(Permanent land) => new PriorityAction.ActivateAbility(
            land.Abilities.OfType<IActivatedAbility>().Single(a => a is not IManaAbility), []);
        game.Script(game.Alice).QueuePriority(Animate(attacker));
        game.Script(game.Bob).QueuePriorityAt(StepStateType.DeclareAttackers, _ => Animate(blocker));
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(attacker, game.Bob)]));
        game.Script(game.Bob).QueueBlockers(new BlockPlan([new(blocker, attacker)]));

        var hit = 0;
        game.Services.EventBus.Subscribe<CombatDamageDealtEvent>(e =>
        {
            if (ReferenceEquals(e.Source, attacker) && ReferenceEquals(e.Target, blocker)) hit += e.Amount;
        });
        var triggers = 0;
        game.Services.EventBus.Subscribe<StackObjectAddedEvent>(e =>
        {
            if (Majik.Core.Stack.StackEntry.Unwrap(e.StackObject) is not ITriggeredAbility ability || !ReferenceEquals(ability.Source, attacker)) return;
            triggers++;
            Assert.True(CurrentCharacteristics.HasType(blocker, CardType.Creature));
            Assert.False(blocker.IsTapped);
            game.Script(game.Bob).QueuePriorityAt(StepStateType.CombatDamage, _ =>
            {
                Assert.False(blocker.IsTapped);
                var target = Assert.Single(game.Services.Stack.TargetableOnStack(),
                    entry => ReferenceEquals(Majik.Core.Stack.StackEntry.Unwrap(entry), ability));
                game.Script(game.Bob).QueueTargets([target]);
                return new PriorityAction.CastSpell(stifle, []);
            });
        });

        await game.RunTurnAsync(game.Alice, 1);

        Assert.Equal(2, hit);
        Assert.Equal(1, triggers);
        Assert.Equal(ZoneType.Graveyard, stifle.Zone);
        Assert.True(blocker.IsPresentOnBattlefield);
        Assert.False(blocker.IsTapped);
        blocker.Tap();
        await game.RunTurnAsync(game.Bob, 2);
        Assert.False(blocker.IsTapped);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task SleepTapsItsGroupTogetherAndHoldsEvenTheCreatureAlreadyTapped(int seats)
    {
        using var game = Table(seats);
        var bears = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var giant = (Permanent)game.Place(game.Bob, "Hill Giant");
        var tapped = (Permanent)game.Place(game.Bob, "Runeclaw Bear");
        var land = (Permanent)game.Place(game.Bob, "Island");
        var other = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        tapped.Tap();

        var observations = new List<(bool Bears, bool Giant)>();
        game.Services.EventBus.Subscribe<PermanentTappedEvent>(e =>
        {
            if (e.Permanent == bears || e.Permanent == giant) observations.Add((bears.IsTapped, giant.IsTapped));
        });

        var sleep = game.Place(game.Alice, "Sleep", ZoneType.Hand);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "2UU");
        Assert.True(await game.CastAsync(game.Alice, sleep, game.Bob));
        await game.ResolveAsync();

        Assert.Equal([(true, true), (true, true)], observations);
        Assert.False(land.IsTapped);
        Assert.False(other.IsTapped);
        var newcomer = (Permanent)game.Place(game.Bob, "Wind Drake");
        newcomer.Tap();
        using (game.Game.EnterScope()) game.Services.Effects.Register(ControlEffects.Gain(other, game.Bob));
        Assert.Same(game.Bob, other.Controller);
        other.Tap();
        await game.RunTurnAsync(game.Bob, 2);
        Assert.False(newcomer.IsTapped);
        Assert.False(other.IsTapped);
        Assert.All(new[] { bears, giant, tapped }, permanent => Assert.True(permanent.IsTapped));
        await game.RunTurnAsync(game.Bob, 2 + seats);
        Assert.All(new[] { bears, giant, tapped }, permanent => Assert.False(permanent.IsTapped));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACopyOfSleepCanHoldTheCreaturesOfADifferentSeat(int seats)
    {
        using var game = Table(seats);
        game.SetTurn(game.Alice);
        var first = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var next = game.Players[^1] == game.Bob ? game.Alice : game.Players[^1];
        var second = (Permanent)game.Place(next, "Hill Giant");
        var sleep = game.Place(game.Alice, "Sleep", ZoneType.Hand);
        var copy = game.Place(game.Alice, "Twincast", ZoneType.Hand);
        game.AddMana(game.Alice, "2UUUU");
        Assert.True(await game.CastAsync(game.Alice, sleep, game.Bob));
        Assert.True(await game.CastAsync(game.Alice, copy, game.Services.Stack.Top!));
        game.Script(game.Alice).QueueYesNo(true);
        game.Script(game.Alice).QueueTargets([next]);
        await game.ResolveAsync();

        Assert.True(first.IsTapped);
        Assert.True(second.IsTapped);
        await game.RunTurnAsync(game.Bob, 2);
        await game.RunTurnAsync(next, next == game.Alice ? 1 + seats : seats);
        Assert.True(first.IsTapped);
        Assert.True(second.IsTapped);
        await game.RunTurnAsync(game.Bob, 2 + seats);
        await game.RunTurnAsync(next, next == game.Alice ? 1 + 2 * seats : 2 * seats);
        Assert.False(first.IsTapped);
        Assert.False(second.IsTapped);
    }

    [Theory]
    [InlineData(2, "Cleric of Chill Depths", "1U", 3)]
    [InlineData(4, "Cleric of Chill Depths", "1U", 3)]
    [InlineData(2, "Labyrinth Minotaur", "3U", 4)]
    [InlineData(4, "Labyrinth Minotaur", "3U", 4)]
    public async Task BlockingHoldsTheVigilantAttackerWithoutTappingIt(int seats, string name, string cost, int toughness)
    {
        using var game = Table(seats);
        var blocker = (Permanent)game.Place(game.Bob, name, ZoneType.Hand);
        game.SetTurn(game.Bob, turn: 2);
        game.AddMana(game.Bob, cost);
        Assert.True(await game.CastAsync(game.Bob, blocker));
        await game.ResolveAsync();
        Assert.Equal((1, toughness), (blocker.GetEffectivePower(), blocker.GetEffectiveToughness()));

        var attacker = (Permanent)game.Place(game.Alice, "Steadfast Sentinel");
        attacker.ClearSummoningSickness();
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(attacker, game.Bob)]));
        game.Script(game.Bob).QueueBlockers(new BlockPlan([new(blocker, attacker)]));
        await game.RunTurnAsync(game.Alice, seats + 1);
        Assert.False(attacker.IsTapped);
        attacker.Tap();
        await game.RunTurnAsync(game.Alice, 2 * seats + 1);
        Assert.True(attacker.IsTapped);
        await game.RunTurnAsync(game.Alice, 3 * seats + 1);
        Assert.False(attacker.IsTapped);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task MesmerizingBenthidsIllusionsBlockAndKeepItHexproof(int seats)
    {
        using var game = Table(seats);
        var benthid = (Permanent)game.Place(game.Bob, "Mesmerizing Benthid", ZoneType.Hand);
        game.SetTurn(game.Bob, turn: 2);
        game.AddMana(game.Bob, "3UU");
        Assert.True(await game.CastAsync(game.Bob, benthid));
        await game.ResolveAsync();

        var tokens = game.Bob.Zones.Battlefield.GetCards().OfType<Permanent>()
            .Where(card => card.IsToken && card.HasSubtype(CardSubtype.Illusion)).ToArray();
        Assert.Equal(2, tokens.Length);
        Assert.All(tokens, token =>
        {
            Assert.Equal((0, 2), (token.GetEffectivePower(), token.GetEffectiveToughness()));
            Assert.Contains(Majik.Core.ValueObjects.ManaColor.Blue, token.GetEffectiveColors());
        });
        Assert.True(benthid.HasEffectiveKeyword("Hexproof"));

        var attacker = (Permanent)game.Place(game.Alice, "Steadfast Sentinel");
        attacker.ClearSummoningSickness();
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(attacker, game.Bob)]));
        game.Script(game.Bob).QueueBlockers(new BlockPlan([new(tokens[0], attacker)]));
        await game.RunTurnAsync(game.Alice, seats + 1);
        Assert.False(tokens[0].IsPresentOnBattlefield);
        Assert.False(attacker.IsTapped);
        Assert.True(benthid.HasEffectiveKeyword("Hexproof"));
        game.Leave(tokens[1], ZoneType.Exile);
        Assert.False(benthid.HasEffectiveKeyword("Hexproof"));
        attacker.Tap();
        await game.RunTurnAsync(game.Alice, 2 * seats + 1);
        Assert.True(attacker.IsTapped);
        await game.RunTurnAsync(game.Alice, 3 * seats + 1);
        Assert.False(attacker.IsTapped);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ReplayingTheCastAndBothUntapStepsReturnsAnUntappedCreature(int seats)
    {
        LiveTable Start()
        {
            var alice = new Seat(Battlefield: ["Sol Ring"]);
            var bob = new Seat(Hand: ["Frost Lynx"], Battlefield: ["Grizzly Bears", "Island", "Island", "Island"]);
            var t = seats == 2 ? LiveTable.Create(alice, bob) : LiveTable.Create(alice, bob, new Seat(), new Seat());
            using var scope = t.Facade.Game.EnterScope();
            var ring = On(t.Alice, "Sol Ring");
            ring.Tap();
            var target = On(t.Bob, "Grizzly Bears");
            Borrow(t.Facade.Game, target, t.Alice, ring);
            t.PreferTargets.Add(target.InstanceId);
            t.KeepOpeningHands = true;
            return t;
        }

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(502));
        var table = Start();
        using var game = table.Facade;
        var lynx = table.In(table.Bob, ZoneType.Hand, "Frost Lynx");
        Assert.True(CardImplementation.IsPlayable(lynx, out var reason), reason);
        GameSnapshot? saved = null;
        table.Observe = p =>
        {
            if (!p.ExpectedKinds.Contains(nameof(PassPriorityCommand))) return;
            if (game.CurrentTurn == seats) Assert.True(On(game.Bob, "Grizzly Bears").IsTapped);
            if (game.CurrentTurn == seats + 1) saved ??= game.SaveSnapshot();
        };
        await table.RunAsync(_ => null, p => p.PlayerId == game.Bob.Id && game.CurrentTurn == 1 && table.IsMain
            && lynx.Zone == ZoneType.Hand ? LiveTable.Cast(lynx) : null, maxTurns: seats + 1, firstPlayerSlot: 1);
        Assert.Empty(table.Problems);
        Assert.NotNull(saved);
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(502));
        using var replay = await GameFacade.FromSnapshot(saved, () => Start().Facade).WaitAsync(HangGuard.Bound);
        foreach (var facade in new[] { game, replay })
        {
            var cat = On(facade.Bob, "Frost Lynx");
            Assert.Equal((2, 2), (cat.GetEffectivePower(), cat.GetEffectiveToughness()));
            Assert.False(On(facade.Bob, "Grizzly Bears").IsTapped);
        }
    }
}
