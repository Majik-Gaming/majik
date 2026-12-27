using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Combat;

public sealed class MyriadInAGameTests
{
    internal const string Patrol = "Wyrm's Crossing Patrol";

    private static TestGame Table(int seats = 4)
    {
        var deck = new TestSeat(Deck: ["Forest", "Forest", "Forest", "Forest", "Forest", "Forest"]);
        return new TestGame(deck, deck, seats >= 3 ? deck : null, dave: seats >= 4 ? deck : null);
    }

    [Fact]
    public async Task FourSeats_OneDeclaredAttackAndTrigger_OneCopyAttacksAndIsExiled()
    {
        using var table = Table();
        var alice = table.Alice;
        var patrol = (Permanent)table.Place(alice, Patrol);
        var bobWalker = table.Place(table.Bob, new Planeswalker("Bob's walker", "", 4));
        var carolWalker = table.Place(table.Carol, new Planeswalker("Carol's walker", "", 4));
        var declarations = new List<CreatureAttacksEvent>();
        var firings = new List<TriggeredAbility>();
        table.Services.EventBus.Subscribe<CreatureAttacksEvent>(declarations.Add);
        table.Services.EventBus.Subscribe<TriggeredAbilityTriggeredEvent>(e =>
        {
            if (e.Ability is TriggeredAbility { KeywordName: "Myriad" } trigger) firings.Add(trigger);
        });

        var script = table.Script(alice);
        script.QueueAttackers(new CombatPlan([new(patrol, bobWalker)]));
        script.QueueYesNo(true);
        script.QueueYesNo(false);
        script.QueueChoice(options =>
        {
            Assert.Equal(new object[] { table.Carol, carolWalker }, options);
            return [carolWalker];
        });
        ObjectRef? enteringObject = null;
        script.QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            var combat = table.Game.Combat!;
            var copy = Assert.Single(combat.AttackingCreatures(), card => !ReferenceEquals(card, patrol));
            Assert.Equal(Patrol, copy.Name);
            Assert.True(copy.IsToken);
            Assert.True(copy.IsTapped);
            enteringObject = copy.Ref;
            Assert.Equal(new Attack(copy.Ref, AttackTarget.Planeswalker(carolWalker), Declared: false), combat.AttackOf(copy));
            return PriorityAction.Pass;
        });
        var exiled = new List<ObjectRef>();
        table.Services.EventBus.Subscribe<CardMovedEvent>(e =>
        {
            if (e.ToZone == ZoneType.Exile && e.ObjectThatLeft is { } left) exiled.Add(left);
        });
        await table.PlayOnAsync(alice, turn: 2, lastTurn: 2);

        Assert.Same(patrol, Assert.Single(declarations).Attacker);
        Assert.Same(patrol, Assert.Single(firings).Source);
        Assert.NotNull(enteringObject);
        Assert.Equal(enteringObject.Value, Assert.Single(exiled));
        Assert.Equal(ZoneType.Battlefield, patrol.Zone);
    }

    [Fact]
    public async Task TwoSeats_TriggerResolvesWithoutChoicesOrCopies()
    {
        using var table = Table(2);
        var patrol = (Permanent)table.Place(table.Alice, Patrol);
        var script = table.Script(table.Alice);
        script.QueueAttackers(new CombatPlan([new(patrol, table.Bob)]));
        var firings = table.Record<TriggeredAbilityTriggeredEvent>();

        await table.PlayOnAsync(table.Alice, turn: 2, lastTurn: 2);

        Assert.Equal("Myriad", Assert.IsType<TriggeredAbility>(Assert.Single(firings).Ability).KeywordName);
        Assert.Empty(script.YesNoAsked);
        Assert.Equal(19, table.Bob.LifeTotal);
    }

    [Fact]
    public async Task OriginalBattleExcludesItsProtector_AndAnotherBattleIsNotOffered()
    {
        using var table = Table(3);
        var alice = table.Alice;
        var script = table.Script(alice);
        script.QueueChoice(_ => [table.Bob]);
        var originalBattle = (Permanent)await table.EnterAsync(alice, "Invasion of Gobakhan // Lightshield Array");
        script.QueueChoice(_ => [table.Carol]);
        await table.EnterAsync(alice, "Invasion of Gobakhan // Lightshield Array");
        await table.ResolveAsync();
        var patrol = (Permanent)table.Place(alice, Patrol);
        var walker = table.Place(table.Carol, new Planeswalker("Carol's walker", "", 4));
        script.QueueAttackers(new CombatPlan([new(patrol, originalBattle)]));
        script.QueueYesNo(true);
        script.QueueChoice(options =>
        {
            Assert.Equal(new object[] { table.Carol, walker }, options);
            return [walker];
        });

        await table.PlayOnAsync(alice, turn: 2, lastTurn: 2);

        Assert.Contains(table.Carol.Name, Assert.Single(script.YesNoAsked));
        Assert.Equal(3, walker.Loyalty);
    }

    [Fact]
    public async Task ScurryFiresTwice_AndEachFiringHasItsOwnDelayedExile()
    {
        using var table = Table(3);
        var scurry = (Permanent)table.Place(table.Alice, "Scurry of Squirrels");
        var script = table.Script(table.Alice);
        script.QueueAttackers(new CombatPlan([new(scurry, table.Bob)]));
        script.QueueYesNo(true);
        script.QueueYesNo(true);
        // Its second line: the creature and both of its copies hit a player, and each hit has its own target (CR 603.3d).
        for (var hit = 0; hit < 3; hit++) script.QueueTargets([scurry]);
        var fires = table.Record<TriggeredAbilityTriggeredEvent>();
        var entries = table.Record<CardMovedEvent>();

        await table.PlayOnAsync(table.Alice, turn: 2, lastTurn: 2);

        Assert.Equal(2, fires.Count(f => f.Ability is TriggeredAbility { KeywordName: "Myriad" }));
        Assert.Equal(2, fires.Count(f => f.Ability is DelayedTriggeredAbility));
        Assert.Equal(2, entries.Count(e => e.ToZone == ZoneType.Exile
            && e.Card is Permanent { IsToken: true } token && token.Name == scurry.Name));
        Assert.Equal(3, scurry.Counters.Count(CounterType.PlusOnePlusOne));
    }

    [Fact]
    public async Task DoubledCopiesChooseSeparately_AndAllAreAttackingAtTheFirstEntryEvent()
    {
        using var table = Table();
        var alice = table.Alice;
        var patrol = (Permanent)table.Place(alice, Patrol);
        table.Place(alice, "Parallel Lives");
        var script = table.Script(alice);
        script.QueueAttackers(new CombatPlan([new(patrol, table.Bob)]));
        var carolWalker = table.Place(table.Carol, new Planeswalker("Carol's walker", "", 4));
        var dave = table.Players[3];
        var daveWalker = table.Place(dave, new Planeswalker("Dave's walker", "", 4));
        script.QueueYesNo(true);
        script.QueueYesNo(true);
        foreach (var (opponent, walker) in new[] { (table.Carol, carolWalker), (dave, daveWalker) })
        {
            script.QueueChoice(options =>
            {
                Assert.Equal(new object[] { opponent, walker }, options);
                return [opponent];
            });
            script.QueueChoice(options =>
            {
                Assert.Equal(new object[] { opponent, walker }, options);
                return [walker];
            });
        }

        var entries = 0;
        table.Services.EventBus.Subscribe<CardMovedEvent>(e =>
        {
            if (e.ToZone != ZoneType.Battlefield || e.Card is not Permanent { IsToken: true } token || token.Name != Patrol)
                return;
            entries++;
            var combat = table.Game.Combat!;
            var copies = combat.AttackingCreatures().Where(c => c.IsToken).ToList();
            Assert.Equal(4, copies.Count);
            Assert.All(copies, copy => Assert.True(copy.IsTapped));
            foreach (var target in new[] { AttackTarget.Player(table.Carol), AttackTarget.Planeswalker(carolWalker),
                         AttackTarget.Player(dave), AttackTarget.Planeswalker(daveWalker) })
                Assert.Single(copies, copy => combat.AttackOf(copy)?.Target == target);
        });

        await table.PlayOnAsync(alice, turn: 2, lastTurn: 2);

        Assert.Equal(4, entries);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DepartedSource_ExileOnlyTheMyriadCopy_UnlessCountered(bool counterExile)
    {
        using var table = Table(3);
        var alice = table.Alice;
        var bob = table.Bob;
        var patrol = (Permanent)table.Place(alice, Patrol);
        var counter = table.Place(bob, "Tale's End", ZoneType.Hand);
        var bolt = table.Place(bob, "Lightning Bolt", ZoneType.Hand);
        var counterpart = table.Place(alice, "Cackling Counterpart", ZoneType.Hand);
        var script = table.Script(alice);
        script.QueueAttackers(new CombatPlan([new(patrol, bob)]));
        script.QueueYesNo(true);
        script.QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            table.AddMana(alice, "CUU");
            script.QueueTargets([patrol]);
            return new PriorityAction.CastSpell(counterpart, []);
        });
        table.Script(bob).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            // Give the copy spell time to resolve and then remove the original before myriad.
            table.Script(bob).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
            {
                Assert.Equal(ZoneType.Graveyard, counterpart.Zone);
                table.AddMana(bob, "R");
                table.Script(bob).QueueTargets([patrol]);
                return new PriorityAction.CastSpell(bolt, []);
            });
            return PriorityAction.Pass;
        });
        ObjectRef? toExile = null;
        script.QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            Assert.Equal(ZoneType.Graveyard, patrol.Zone);
            var copy = Assert.Single(table.Game.Combat!.AttackingCreatures());
            Assert.True(copy.IsToken);
            Assert.Equal(Patrol, copy.Name);
            toExile = copy.Ref;
            return PriorityAction.Pass;
        });
        if (counterExile)
        {
            table.Script(bob).QueuePriorityAt(StepStateType.EndOfCombat, ctx =>
            {
                var exile = Assert.IsType<DelayedTriggeredAbility>(Assert.Single(ctx.Stack.GetAll()));
                table.AddMana(bob, "CU");
                table.Script(bob).QueueTargets([exile]);
                return new PriorityAction.CastSpell(counter, []);
            });
        }
        var moves = table.Record<CardMovedEvent>();

        await table.PlayOnAsync(alice, turn: 2, lastTurn: 2);

        Assert.NotNull(toExile);
        var deaths = moves.Where(e => e.ToZone == ZoneType.Exile).ToList();
        if (counterExile)
        {
            Assert.Empty(deaths);
            Assert.Equal(ZoneType.Graveyard, counter.Zone);
        }
        else
        {
            Assert.Equal(toExile, Assert.Single(deaths).ObjectThatLeft);
        }
        Assert.Equal(counterExile ? 2 : 1, alice.Zones.Battlefield.GetCards()
            .OfType<Permanent>().Count(c => c.IsToken && c.Name == Patrol));
    }

    [Fact]
    public async Task AChosenWalkerThatLeavesDoesNotRedirectTheCopy()
    {
        using var table = Table(3);
        var alice = table.Alice;
        var patrol = (Permanent)table.Place(alice, Patrol);
        var walker = table.Place(table.Carol, new Planeswalker("Carol's walker", "", 4));
        var script = table.Script(alice);
        script.QueueAttackers(new CombatPlan([new(patrol, table.Bob)]));
        script.QueueYesNo(true);
        script.QueueChoice(_ =>
        {
            table.Services.Zones.MoveCard(walker, ZoneType.Battlefield, ZoneType.Graveyard);
            return [walker];
        });
        var seen = false;
        script.QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            seen = true;
            var copy = Assert.Single(alice.Zones.Battlefield.GetCards().OfType<Permanent>(), p => p.IsToken);
            Assert.True(copy.IsTapped);
            Assert.Null(table.Game.Combat!.AttackOf(copy));
            return PriorityAction.Pass;
        });

        await table.PlayOnAsync(alice, turn: 2, lastTurn: 2);

        Assert.True(seen);
        Assert.Equal(20, table.Carol.LifeTotal);
    }


    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public async Task ForkKeepsTheDelayedExile(bool registered, bool stacked)
    {
        using var table = Table(4);
        var alice = table.Alice;
        var patrol = (Permanent)table.Place(alice, Patrol);
        var script = table.Script(alice);
        script.QueueAttackers(new CombatPlan([new(patrol, table.Bob)]));
        script.QueueYesNo(true);
        script.QueueYesNo(true);
        var moves = table.Record<CardMovedEvent>();
        ObjectRef[] liveCopies = [];

        void CheckFork(DelayedTriggeredAbility original)
        {
            var tokens = alice.Zones.Battlefield.GetCards().OfType<Permanent>().Where(card => card.IsToken).ToArray();
            Assert.Equal(2, tokens.Length);
            liveCopies = tokens.Select(token => token.Ref).ToArray();
            Assert.Equal(registered, table.Services.Triggers.Registered.Contains(original));
            Assert.Equal(!registered && !stacked ? 1 : 0, table.Services.Triggers.PendingCount);

            var fork = SandboxGame.From(table.Players, new GameRandom(1),
                _ => new ScriptedAgent { PlainAnswers = true }, table.Services.Stack,
                table.Services.TurnState, table.Services.Cards);
            Assert.True(fork.State.IsComplete);
            var carried = Assert.IsType<DelayedTriggeredAbility>(stacked
                ? fork.Game.Services.Stack.Top : Assert.Single(fork.Game.Services.Triggers.WaitingOrDelayed));
            Assert.NotSame(original, carried);
            Assert.Equal(original.Id, carried.Id);
            var local = tokens.Select(token => fork.State.CopyOf(token)).ToArray();
            Assert.All(local, token => Assert.Contains(carried.About.Named, named => ReferenceEquals(token, named.Current)));
            var exiles = new List<CardMovedEvent>();
            fork.Bus.Subscribe<CardMovedEvent>(move =>
            {
                if (move.ToZone == ZoneType.Exile) exiles.Add(move);
            });

            Task.Run(async () =>
            {
                var driver = fork.Driver;
                using var scope = driver.Open();
                driver.SetPosition(fork.Game.Players[0], table.Game.TurnNumber,
                    registered ? StepStateType.DeclareBlockers : StepStateType.EndOfCombat);
                if (registered) driver.BeginStep(StepStateType.EndOfCombat);
                await driver.PriorityRoundAsync();
            }).GetAwaiter().GetResult();
            Assert.Equal(local.Length, exiles.Count);
            Assert.All(local, token => Assert.Single(exiles, move => ReferenceEquals(move.Card, token)));
            Assert.All(liveCopies, reference => Assert.Single(exiles, move => move.ObjectThatLeft == reference));
            Assert.All(tokens, token => Assert.Equal(ZoneType.Battlefield, token.Zone));
            Assert.DoesNotContain(moves, move => move.ToZone == ZoneType.Exile);
        }

        if (registered || stacked)
        {
            var step = registered ? StepStateType.DeclareBlockers : StepStateType.EndOfCombat;
            script.QueuePriorityAt(step, _ =>
            {
                CheckFork(Assert.IsType<DelayedTriggeredAbility>(stacked
                    ? table.Services.Stack.Top : Assert.Single(table.Services.Triggers.WaitingOrDelayed)));
                return PriorityAction.Pass;
            });
        }
        else
        {
            table.Services.EventBus.Subscribe<TriggeredAbilityTriggeredEvent>(raised =>
            {
                if (raised.Ability is DelayedTriggeredAbility delayed) CheckFork(delayed);
            });
        }

        await table.PlayOnAsync(alice, turn: 2, lastTurn: 2);

        Assert.Equal(2, liveCopies.Length);
        var liveExiles = moves.Where(move => move.ToZone == ZoneType.Exile).ToArray();
        Assert.Equal(liveCopies.Length, liveExiles.Length);
        Assert.All(liveCopies, reference => Assert.Single(liveExiles, move => move.ObjectThatLeft == reference));
    }

    [Theory]
    [InlineData("Grizzly Bears", 4, 2, 0)]
    [InlineData(Patrol, 2, 0, 0)]
    [InlineData(Patrol, 3, 0, 1)]
    [InlineData(Patrol, 4, 0, 2)]
    [InlineData(Patrol, 4, 1, 4)]
    [InlineData(Patrol, 4, 2, 8)]
    public async Task ResolutionWorkFollowsSeatsAndReplacementCreatedTokens(string name, int seats, int doublers, int count)
    {
        using var table = Table(seats);
        var alice = table.Alice;
        var attacker = (Permanent)table.Place(alice, name);
        for (var i = 0; i < doublers; i++) table.Place(alice, "Parallel Lives");
        var script = table.Script(alice);
        script.QueueAttackers(new CombatPlan([new(attacker, table.Bob)]));
        if (name == Patrol)
            foreach (var opponent in table.Players.Skip(2))
            {
                table.Place(opponent, new Planeswalker("Eligible walker", "", 8));
                script.QueueYesNo(true);
            }

        var destinationChoices = 0;
        for (var i = 0; i < count; i++)
            script.QueueChoice(options =>
            {
                destinationChoices++;
                return [options[0]];
            });
        var moves = table.Record<CardMovedEvent>();

        await table.PlayOnAsync(alice, turn: 2, lastTurn: 2);

        Assert.Equal(name == Patrol ? seats - 2 : 0, script.YesNoAsked.Count);
        Assert.Equal(count, destinationChoices);
        Assert.Equal(count, moves.Count(e => e.ToZone == ZoneType.Battlefield && e.Card is Permanent { IsToken: true }));
    }

    [Theory]
    [InlineData(0, 4)]
    [InlineData(1, 3)]
    public async Task CopyCreationAwaitsTheControllersReplacementOrder(int choice, int count)
    {
        using var table = Table(3);
        var alice = table.Alice;
        var patrol = (Permanent)table.Place(alice, Patrol);
        table.Services.Replacements.Register(new LambdaReplacement<TokenCreationIntent>(
            (_, _) => true, (intent, _) => intent with { Count = intent.Count * 2 }));
        table.Services.Replacements.Register(new LambdaReplacement<TokenCreationIntent>(
            (_, _) => true, (intent, _) => intent with { Count = intent.Count + 1 }));
        var script = table.Script(alice);
        script.QueueAttackers(new CombatPlan([new(patrol, table.Bob)]));
        script.QueueYesNo(true);
        script.QueueReplacementOrder(choice);
        var moves = table.Record<CardMovedEvent>();

        await table.PlayOnAsync(alice, turn: 2, lastTurn: 2);

        Assert.Equal(2, Assert.Single(script.ReplacementOrdersAsked).Count);
        Assert.Equal(count, moves.Count(e => e.ToZone == ZoneType.Battlefield && e.Card is Permanent { IsToken: true }));
    }


    [Fact]
    public async Task ForkRestoresTheKeywordFiringAndItsOriginalDefender()
    {
        using var table = Table(3);
        var alice = table.Alice;
        var patrol = (Permanent)table.Place(alice, Patrol);
        var walker = table.Place(table.Bob, new Planeswalker("Bob's walker", "", 4));
        var script = table.Script(alice);
        script.QueueAttackers(new CombatPlan([new(patrol, walker)]));
        script.QueueYesNo(false);
        var observed = false;
        script.QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            observed = true;
            var forkScript = new ScriptedAgent { PlainAnswers = true };
            forkScript.QueueYesNo(true);
            var fork = SandboxGame.From(table.Players, new GameRandom(1),
                p => p.Id == alice.Id ? forkScript : new ScriptedAgent { PlainAnswers = true }, table.Services.Stack);
            Assert.True(fork.State.IsComplete);
            var copyAlice = fork.State.PlayerFor(alice);
            var copyCarol = fork.State.PlayerFor(table.Carol);
            Task.Run(async () =>
            {
                using var scope = fork.Driver.Open();
                fork.Driver.SetPosition(copyAlice, 2, StepStateType.DeclareAttackers);
                await fork.Driver.PriorityRoundAsync();
                var token = Assert.Single(copyAlice.Zones.Battlefield.GetCards().OfType<Permanent>(), card => card.IsToken);
                Assert.Equal(AttackTarget.Player(copyCarol), fork.Game.Combat!.AttackOf(token)?.Target);
            }).GetAwaiter().GetResult();
            Assert.DoesNotContain(alice.Zones.Battlefield.GetCards(), card => card is Permanent { IsToken: true });
            return PriorityAction.Pass;
        });

        await table.PlayOnAsync(alice, turn: 2, lastTurn: 2);

        Assert.True(observed);
    }


    [Fact]
    public async Task AnOpponentWhoLeavesDuringTheChoiceGetsNoCopies()
    {
        using var table = Table();
        var alice = table.Alice;
        var carol = table.Carol;
        var dave = table.Players[3];
        var patrol = (Permanent)table.Place(alice, Patrol);
        var walker = table.Place(carol, new Planeswalker("Carol's walker", "", 4));
        var script = table.Script(alice);
        script.QueueAttackers(new CombatPlan([new(patrol, table.Bob)]));
        script.QueueYesNo(true);
        script.QueueYesNo(true);
        script.QueueChoice(_ =>
        {
            table.Game.Leave(carol, LeaveReason.Conceded);
            return [walker];
        });
        var moves = table.Record<CardMovedEvent>();

        await table.PlayOnAsync(alice, turn: 2, lastTurn: 2);

        Assert.True(carol.HasLost);
        Assert.Equal(19, dave.LifeTotal);
        Assert.Single(moves, e => e.ToZone == ZoneType.Battlefield && e.Card is Permanent { IsToken: true });
    }

}
