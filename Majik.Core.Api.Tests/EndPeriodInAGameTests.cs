using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

// CR 725 — ending the turn or the combat phase: the shared operation, run by an activated ability.
// Time Stop's games are TimeStopInAGameTests.
public sealed class EndPeriodInAGameTests
{
    private static readonly string[] Library = ["Forest", "Forest", "Forest", "Forest", "Forest"];

    private static TestGame NewGame(int seats, string[]? commanders = null)
    {
        var alice = new TestSeat(Deck: Library, Commanders: commanders);
        var other = new TestSeat(Deck: Library, Commanders: commanders);
        return seats == 2
            ? new TestGame(alice, other, format: commanders is null ? default : Majik.Core.Rules.GameFormat.Commander)
            : new TestGame(alice, other, other, dave: other,
                format: commanders is null ? default : Majik.Core.Rules.GameFormat.Commander);
    }

    private static ActivatedAbility Clock(TestGame game, Player controller, EndedPeriod period, params IEffect[] first)
    {
        var clock = (Card)game.Place(controller, new Artifact("Stopwatch", "{0}"));
        var ability = new ActivatedAbility(clock, controller,
            effects: [.. first, new Effect("End it", ctx => EndPeriod.RunAsync(ctx, period))]);
        clock.AddAbility(ability);
        return ability;
    }

    private static void ActivateAt(TestGame game, Player player, StepStateType step, ActivatedAbility ability,
        Action? before = null) =>
        game.Script(player).QueuePriorityAt(step, _ =>
        {
            before?.Invoke();
            return new PriorityAction.ActivateAbility(ability, []);
        });

    private static List<StepStateType> Steps(TestGame game)
    {
        var seen = new List<StepStateType>();
        game.Services.EventBus.Subscribe<StepStartedEvent>(e => seen.Add(e.StepType));
        return seen;
    }

    private static TriggeredAbility OnExile(TestGame game, Player controller, Action act)
    {
        var watcher = (Card)game.Place(controller, new Artifact("Exile Watcher", "{0}"));
        var trigger = new TriggeredAbility(watcher, controller,
            new EventTriggerCondition<CardMovedEvent>((e, _) => e.ToZone == ZoneType.Exile, ZoneTriggerTiming.Ordinary),
            effects: [new Effect("Note the exile", act)]);
        game.Services.Triggers.RegisterTriggeredAbility(trigger);
        return trigger;
    }

    private static Effect DeathWatchEffect(List<string> log) => new("Note the death", () => log.Add("death"));

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheStackIsExiled_CopiesAndAbilitiesCeaseToExist_AndNothingResolves(int seats)
    {
        using var game = NewGame(seats);
        var (alice, bob) = (game.Alice, game.Bob);
        var ran = new List<string>();
        Effect Note(string what) => new(what, () => ran.Add(what));
        var under = new Instant("Waiting Instant", "{0}");
        var waiting = game.PushSpell(bob, under, Note("waiting spell"));
        SpellCopier.PushCopyOfTopSpell(game.Services.Stack, waiting, alice);
        var source = (Card)game.Place(bob, new Artifact("Quiet Engine", "{0}"));
        using (game.Game.EnterScope())
            game.Services.Stack.Push(new ActivatedAbility(source, bob, effects: [Note("waiting ability")]));
        var resolver = new Instant("Last Word", "{0}");
        var exileSeen = 0;
        OnExile(game, bob, () => exileSeen++);
        var doomed = (Permanent)game.Place(alice, "Grizzly Bears");
        var deaths = new TriggeredAbility(source, bob,
            new EventTriggerCondition<CardMovedEvent>((e, _) => e.ToZone == ZoneType.Graveyard, ZoneTriggerTiming.Ordinary),
            effects: [DeathWatchEffect(ran)]);
        game.Services.Triggers.RegisterTriggeredAbility(deaths);
        game.SetTurn(alice);
        game.PushSpell(alice, resolver,
            new Effect("Lose a creature first", () => game.Leave(doomed, ZoneType.Graveyard)),
            new Effect("End the turn", ctx => EndPeriod.RunAsync(ctx, EndedPeriod.Turn)));
        var countered = game.Record<Majik.Core.Domain.DomainEvents.SpellCounteredEvent>();

        await game.ResolveAsync();

        game.Services.Stack.IsEmpty.Should().BeTrue();
        game.Services.Stack.OnStack().Should().BeEmpty();
        under.Zone.Should().Be(ZoneType.Exile);
        resolver.Zone.Should().Be(ZoneType.Exile, "the resolving spell is exiled, not put into the graveyard");
        bob.Zones.Exile.GetCards().Should().Equal(under);
        alice.Zones.Exile.GetCards().Should().Equal([resolver], "the copy's card is the original: it moves once");
        source.Zone.Should().Be(ZoneType.Battlefield);
        ran.Should().BeEmpty();
        countered.Should().BeEmpty();
        game.Services.Triggers.PendingCount.Should().Be(2,
            "what triggered during the process waits (CR 725.1f); the death before it is gone (CR 725.1a)");
        game.Game.PeriodEnding.Should().Be(EndedPeriod.Turn);
        exileSeen.Should().Be(0);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task EndingInUpkeepSkipsToCleanup_AndKeepsWhatWaitsForLater(int seats)
    {
        using var game = NewGame(seats);
        var alice = game.Alice;
        for (var i = 0; i < 9; i++) game.Place(alice, "Forest", ZoneType.Hand);
        var bears = (Permanent)game.Place(alice, "Grizzly Bears");
        var endSteps = 0;
        var source = (Card)game.Place(alice, new Artifact("Hourglass", "{0}"));
        game.Services.Triggers.RegisterDelayed(new DelayedTriggeredAbility(source, alice,
            Triggers.OnStepBegin(alice, StepStateType.End), About.NoObject,
            effects: [new Effect("End step", () => endSteps++)]));
        game.Services.ExtraTurns.EnqueueExtraTurn(alice);
        var steps = Steps(game);
        var priorities = 0;
        ActivateAt(game, alice, StepStateType.Upkeep, Clock(game, alice, EndedPeriod.Turn),
            () =>
            {
                game.Services.Effects.Register(Majik.Core.Effects.PtEffects.PumpUntilEndOfTurn(bears, 3, 3));
                Majik.Core.Effects.DamageFunnel.Deal(bears, 1, source, events: game.Services.EventBus);
            });
        game.Services.EventBus.Subscribe<Majik.Core.Domain.DomainEvents.PriorityReceivedEvent>(_ => priorities++);

        await game.RunTurnAsync(alice);

        steps.Should().Equal(StepStateType.Untap, StepStateType.Upkeep, StepStateType.Cleanup);
        alice.Zones.Hand.Count.Should().Be(7);
        bears.GetEffectivePower().Should().Be(2);
        bears.MarkedDamage.Should().Be(0);
        endSteps.Should().Be(0);
        game.Services.ExtraTurns.Pending.Should().Be(1);
        game.Game.PeriodEnding.Should().BeNull();

        await game.RunTurnAsync(alice, 3);

        endSteps.Should().Be(1, "the delayed ability waits for the next end step");
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task WhatTriggersDuringTheProcessResolvesInCleanup_ThenASecondCleanup(int seats)
    {
        using var game = NewGame(seats);
        var alice = game.Alice;
        var steps = Steps(game);
        var resolvedIn = new List<StepStateType>();
        OnExile(game, game.Bob, () => resolvedIn.Add(steps[^1]));
        var ability = Clock(game, alice, EndedPeriod.Turn);
        var response = new Instant("Shut Out", "{0}");
        ActivateAt(game, alice, StepStateType.PreCombatMain, ability, () => game.PushSpell(game.Bob, response));

        await game.RunTurnAsync(alice);

        response.Zone.Should().Be(ZoneType.Exile);
        resolvedIn.Should().Equal(StepStateType.Cleanup);
        steps.Should().Equal(StepStateType.Untap, StepStateType.Upkeep, StepStateType.Draw, StepStateType.PreCombatMain,
            StepStateType.Cleanup, StepStateType.Cleanup);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task EndingTheTurnInCleanupBeginsAnotherCleanup(int seats)
    {
        using var game = NewGame(seats);
        var alice = game.Alice;
        var steps = Steps(game);
        var source = (Card)game.Place(alice, new Artifact("Hourglass", "{0}"));
        game.Services.Triggers.RegisterDelayed(new DelayedTriggeredAbility(source, alice,
            Triggers.OnStepBegin(alice, StepStateType.Cleanup), About.NoObject,
            effects: [new Effect("End it", ctx => EndPeriod.RunAsync(ctx, EndedPeriod.Turn))]));

        await game.RunTurnAsync(alice);

        steps.Count(s => s == StepStateType.Cleanup).Should().Be(2);
    }

    [Theory]
    [InlineData(2, true)]
    [InlineData(4, true)]
    [InlineData(4, false)]
    public async Task EndingCombatAfterBlocksDealsNoDamage_AndGoesToTheNextPhase(int seats, bool extraCombat)
    {
        using var game = NewGame(seats);
        var (alice, bob) = (game.Alice, game.Bob);
        var attacker = (Permanent)game.Place(alice, "Grizzly Bears");
        var blocker = (Permanent)game.Place(bob, "Grizzly Bears");
        game.Script(alice).QueueAttackers(new CombatPlan([new AttackerDeclaration(attacker, bob)]));
        game.Script(bob).QueueBlockers(new BlockPlan([new BlockerDeclaration(blocker, attacker)]));
        var steps = Steps(game);
        var endOfCombat = new List<int>();
        var source = (Card)game.Place(alice, new Artifact("Hourglass", "{0}"));
        game.Services.Triggers.RegisterDelayed(new DelayedTriggeredAbility(source, alice,
            Triggers.OnStepBegin(alice, StepStateType.EndOfCombat), About.NoObject,
            effects: [new Effect("End of combat", () => endOfCombat.Add(steps.Count))]));
        ActivateAt(game, alice, StepStateType.DeclareBlockers, Clock(game, alice, EndedPeriod.CombatPhase), () =>
        {
            game.Services.Effects.Register(Majik.Core.Effects.PtEffects.PumpUntilEndOfTurn(attacker, 3, 3));
            game.Services.Effects.Register(Majik.Core.Effects.PtEffects.Pump(blocker, 1, 1, Majik.Core.Layers.DurationDef.UntilEndOfCombat));
            if (extraCombat) game.Game.Services.Registries.AdditionalCombats.EnqueueAdditional();
        });
        var boostAfter = -1;
        var blockerAfter = -1;
        game.Script(alice).QueuePriorityAt(extraCombat ? StepStateType.BeginningOfCombat : StepStateType.PostCombatMain,
            _ => PriorityAction.Pass);
        game.Services.EventBus.Subscribe<StepStartedEvent>(e =>
        {
            if (!steps.Contains(StepStateType.DeclareBlockers) || boostAfter >= 0) return;
            if (e.StepType == StepStateType.DeclareBlockers) return;
            (boostAfter, blockerAfter) = (attacker.GetEffectivePower(), blocker.GetEffectivePower());
        });

        await game.RunTurnAsync(alice);

        bob.LifeTotal.Should().Be(20);
        attacker.Zone.Should().Be(ZoneType.Battlefield);
        blocker.Zone.Should().Be(ZoneType.Battlefield);
        game.Game.Combat.Should().BeNull();
        game.Game.PeriodEnding.Should().BeNull();
        (boostAfter, blockerAfter).Should().Be((5, 2), "until end of turn stays, until end of combat has ended");
        var afterBlocks = steps.Skip(steps.IndexOf(StepStateType.DeclareBlockers) + 1).ToList();
        afterBlocks.Should().NotContain(StepStateType.CombatDamage);
        if (extraCombat)
        {
            afterBlocks[0].Should().Be(StepStateType.BeginningOfCombat);
            endOfCombat.Should().ContainSingle("the delayed ability waits for the added combat's own end of combat");
        }
        else
        {
            afterBlocks.Should().Equal(StepStateType.PostCombatMain, StepStateType.End, StepStateType.Cleanup);
            endOfCombat.Should().BeEmpty();
        }
    }

    [Theory]
    [InlineData(2, StepStateType.BeginningOfCombat, false)]
    [InlineData(4, StepStateType.DeclareAttackers, false)]
    [InlineData(2, StepStateType.CombatDamage, false)]
    [InlineData(4, StepStateType.EndOfCombat, false)]
    [InlineData(4, StepStateType.CombatDamage, true)]
    [InlineData(2, StepStateType.DeclareAttackers, true)]
    public async Task EndingFromEachCombatStepStopsThereAndNoLaterDamageIsDealt(int seats, StepStateType at, bool endsTurn)
    {
        using var game = NewGame(seats);
        var (alice, bob) = (game.Alice, game.Bob);
        // Double strike: a first and a second damage step (CR 510.4).
        var ace = (Permanent)game.Place(alice, "Fencing Ace");
        game.Script(alice).QueueAttackers(new CombatPlan([new AttackerDeclaration(ace, bob)]));
        var steps = Steps(game);
        ActivateAt(game, alice, at, Clock(game, alice, endsTurn ? EndedPeriod.Turn : EndedPeriod.CombatPhase));

        await game.RunTurnAsync(alice);

        bob.LifeTotal.Should().Be(at switch
        {
            StepStateType.CombatDamage => 19,
            StepStateType.EndOfCombat => 18,
            _ => 20,
        });
        game.Game.Combat.Should().BeNull();
        var after = steps.Skip(steps.IndexOf(at) + 1).ToList();
        after.Should().Equal(endsTurn
            ? [StepStateType.Cleanup]
            : [StepStateType.PostCombatMain, StepStateType.End, StepStateType.Cleanup]);
    }

    [Theory]
    [InlineData(4)]
    public async Task TheActivePlayerWhoLosesAsTheStateIsCheckedGetsNoFurtherStep(int seats)
    {
        using var game = NewGame(seats);
        var alice = game.Alice;
        var steps = Steps(game);
        ActivateAt(game, alice, StepStateType.PreCombatMain,
            Clock(game, alice, EndedPeriod.Turn, new Effect("Drain", () => alice.LoseLife(20))));

        await game.RunTurnAsync(alice);

        alice.HasLost.Should().BeTrue();
        steps.Should().NotContain(StepStateType.End).And.NotContain(StepStateType.BeginningOfCombat);
        steps[^1].Should().Be(StepStateType.Cleanup);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task EndingCombatOutsideCombatDoesNothing(int seats)
    {
        using var game = NewGame(seats);
        var alice = game.Alice;
        var waiting = new Instant("Waiting Instant", "{0}");
        var resolved = 0;
        ActivateAt(game, alice, StepStateType.PreCombatMain, Clock(game, alice, EndedPeriod.CombatPhase),
            () => game.PushSpell(game.Bob, waiting, new Effect("Resolve", () => resolved++)));

        await game.RunTurnAsync(alice);

        resolved.Should().Be(1);
        waiting.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Theory]
    [InlineData(2, true)]
    [InlineData(4, false)]
    public async Task AnExiledCommanderSpellIsOfferedTheCommandZoneBeforeTheTurnSkips(int seats, bool accept)
    {
        using var game = NewGame(seats, commanders: ["Isamaru, Hound of Konda"]);
        var alice = game.Alice;
        var commander = game.CommandersOf(alice)[0];
        game.Script(alice).QueueYesNo(accept);
        var steps = Steps(game);
        ActivateAt(game, alice, StepStateType.PreCombatMain, Clock(game, alice, EndedPeriod.Turn), () =>
        {
            using (game.Game.EnterScope())
            {
                game.Services.Zones.MoveCard(commander, ZoneType.Command, ZoneType.Stack, alice);
                game.Services.Stack.Push(new Majik.Core.Spells.Spell(commander, alice, effects: []));
            }
        });

        await game.RunTurnAsync(alice);

        commander.Zone.Should().Be(accept ? ZoneType.Command : ZoneType.Exile);
        steps.Should().EndWith(StepStateType.Cleanup).And.NotContain(StepStateType.End);
    }

    [Theory]
    [InlineData(4, true)]
    [InlineData(4, false)]
    public async Task APlayerWhoLosesAsTheStateIsCheckedLeaves_AndTheGameSkipsAhead(int seats, bool endsTurn)
    {
        var period = endsTurn ? EndedPeriod.Turn : EndedPeriod.CombatPhase;
        using var game = NewGame(seats);
        var alice = game.Alice;
        var steps = Steps(game);
        var theirs = new Instant("Their Instant", "{0}");
        var step = period == EndedPeriod.Turn ? StepStateType.PreCombatMain : StepStateType.BeginningOfCombat;
        ActivateAt(game, alice, step,
            Clock(game, alice, period, new Effect("Drain", () => game.Bob.LoseLife(20))),
            () => game.PushSpell(game.Bob, theirs));

        await game.RunTurnAsync(alice);

        game.Bob.HasLost.Should().BeTrue();
        game.Services.Stack.IsEmpty.Should().BeTrue();
        game.Game.PeriodEnding.Should().BeNull();
        steps.Should().Contain(StepStateType.Cleanup).And.NotContain(StepStateType.DeclareAttackers);
        if (period == EndedPeriod.CombatPhase)
            steps.Should().Contain(StepStateType.PostCombatMain).And.NotContain(StepStateType.EndOfCombat);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ABotThatWouldAttackIsNotAskedOnceCombatIsEnded(int seats)
    {
        using var game = NewGame(seats);
        var (alice, bob) = (game.Alice, game.Bob);
        var attacker = (Permanent)game.Place(alice, "Grizzly Bears");
        attacker.ResetTurnState();
        game.SetAgent(alice, Majik.Bot.BotSeat.Create(alice, "Test", 1));
        var declared = 0;
        game.Services.EventBus.Subscribe<Majik.Core.Domain.DomainEvents.AttackersDeclaredEvent>(_ => declared++);
        var source = (Card)game.Place(bob, new Artifact("Hourglass", "{0}"));
        game.Services.Triggers.RegisterDelayed(new DelayedTriggeredAbility(source, bob,
            Triggers.OnStepBegin(alice, StepStateType.BeginningOfCombat), About.NoObject,
            effects: [new Effect("End it", ctx => EndPeriod.RunAsync(ctx, EndedPeriod.CombatPhase))]));

        await game.RunTurnAsync(alice);

        declared.Should().Be(0);
        bob.LifeTotal.Should().Be(20);

        await game.RunTurnAsync(alice, 3);

        declared.Should().Be(1, "the next turn's combat is untouched");
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AForkMadeInTheCleanupOfAnEndedTurnHasNothingLeftToSkip(int seats)
    {
        using var game = NewGame(seats);
        var alice = game.Alice;
        OnExile(game, game.Bob, () => { });
        ClonedGame? fork = null;
        ActivateAt(game, alice, StepStateType.PreCombatMain, Clock(game, alice, EndedPeriod.Turn),
            () => game.PushSpell(game.Bob, new Instant("Shut Out", "{0}")));
        game.Script(alice).QueuePriorityAt(StepStateType.Cleanup, _ =>
        {
            fork = GameStateCloner.Clone(game.Players, game.Services.Stack);
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(alice);

        fork.Should().NotBeNull();
        fork!.Players[0].Game!.PeriodEnding.Should().BeNull();
        fork.Players[1].Zones.Exile.Count.Should().Be(1);
    }

    [Theory]
    [InlineData(2, StepStateType.PreCombatMain, true)]
    [InlineData(4, StepStateType.DeclareBlockers, true)]
    [InlineData(2, StepStateType.DeclareBlockers, false)]
    [InlineData(4, StepStateType.EndOfCombat, true)]
    [InlineData(4, StepStateType.EndOfCombat, false)]
    [InlineData(4, StepStateType.Cleanup, true)]
    public async Task AForkMadeWhileThePeriodIsBeingEndedEndsItToo(int seats, StepStateType at, bool endsTurn)
    {
        using var game = NewGame(seats);
        var (alice, bob) = (game.Alice, game.Bob);
        var bears = (Permanent)game.Place(alice, "Grizzly Bears");
        game.Script(alice).QueueAttackers(new CombatPlan([new AttackerDeclaration(bears, bob)]));
        SandboxGame? fork = null;
        SandboxGame? nested = null;
        // The instruction after the ending asks something: the copy is made there.
        var source = (Card)game.Place(alice, new Artifact("Hourglass", "{0}"));
        IEffect[] effects =
        [
            new Effect("End it", ctx => EndPeriod.RunAsync(ctx, endsTurn ? EndedPeriod.Turn : EndedPeriod.CombatPhase)),
            new Effect("Copy the game", () =>
            {
                if (fork is null) game.AddMana(alice, "G");
                fork ??= SandboxGame.From(game.Players, new Majik.Core.Random.GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true });
                nested ??= SandboxGame.From(fork.State.Players, new Majik.Core.Random.GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true });
            }),
        ];
        game.Services.Triggers.RegisterDelayed(new DelayedTriggeredAbility(source, alice,
            Triggers.OnStepBegin(alice, at), About.NoObject, effects: effects));
        await game.RunTurnAsync(alice);
        var life = bob.LifeTotal;

        foreach (var copy in new[] { nested!, fork! })
        {
            var steps = new List<StepStateType>();
            var asked = new List<StepStateType>();
            var pool = -1;
            copy.Bus.Subscribe<StepStartedEvent>(e =>
            {
                if (steps.Count == 0) pool = copy.State.Players.Single(p => p.Id == alice.Id).ManaPool.Units.Count();
                steps.Add(e.StepType);
            });
            copy.Bus.Subscribe<Majik.Core.Domain.DomainEvents.PriorityReceivedEvent>(_ => asked.Add(steps.Count == 0 ? at : steps[^1]));

            await copy.ResumeAsync(at.ToPhaseStateType(), copy.State.Players.Single(p => p.Id == alice.Id), 2, maxTurns: 2, within: at);

            pool.Should().Be(0, "the mana of the step that was ended is gone (CR 500.5)");
            asked.Should().NotContain(at, "nobody gets priority in what was ended");
            steps.Should().Equal(endsTurn
                ? [StepStateType.Cleanup]
                : [StepStateType.PostCombatMain, StepStateType.End, StepStateType.Cleanup]);
            copy.State.Players.Single(p => p.Id == bob.Id).LifeTotal.Should().Be(life);
            copy.Game.PeriodEnding.Should().BeNull();
            copy.Game.Combat.Should().BeNull();
        }
        game.Game.PeriodEnding.Should().BeNull();
    }

    // The bots' planning search plays its copies on with this resume.
    [Theory]
    [InlineData(2, StepStateType.DeclareBlockers, true)]
    [InlineData(4, StepStateType.DeclareBlockers, false)]
    [InlineData(2, StepStateType.CombatDamage, false)]
    [InlineData(4, StepStateType.End, true)]
    public async Task AResumedForkEndsThePeriodAsTheGameDoes(int seats, StepStateType at, bool endsTurn)
    {
        using var game = NewGame(seats);
        var (alice, bob) = (game.Alice, game.Bob);
        var ace = (Permanent)game.Place(alice, "Fencing Ace");
        game.Script(alice).QueueAttackers(new CombatPlan([new AttackerDeclaration(ace, bob)]));
        SandboxGame? fork = null;
        game.Script(alice).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            fork = SandboxGame.From(game.Players, new Majik.Core.Random.GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true });
            return PriorityAction.Pass;
        });
        await game.RunTurnAsync(alice);
        var mine = fork!.State.PlayerFor(alice);
        var steps = new List<StepStateType>();
        fork.Bus.Subscribe<StepStartedEvent>(e => steps.Add(e.StepType));
        fork.Game.Services.Triggers.RegisterDelayed(new DelayedTriggeredAbility(
            mine.Zones.Battlefield.GetCards().Single(), mine, Triggers.OnStepBegin(mine, at), About.NoObject,
            effects: [new Effect("End it", ctx => EndPeriod.RunAsync(ctx, endsTurn ? EndedPeriod.Turn : EndedPeriod.CombatPhase))]));

        await fork.ResumeAsync(PhaseStateType.Combat, mine, 2, maxTurns: 2, within: StepStateType.DeclareAttackers);

        steps.Skip(steps.IndexOf(at) + 1).Should().Equal(endsTurn
            ? [StepStateType.Cleanup]
            : [StepStateType.PostCombatMain, StepStateType.End, StepStateType.Cleanup]);
        fork.State.PlayerFor(bob).LifeTotal.Should().Be(at switch
        {
            StepStateType.CombatDamage => 19,
            StepStateType.End => 18,
            _ => 20,
        });
    }

    [Theory]
    [InlineData(2, StepStateType.PreCombatMain)]
    [InlineData(4, StepStateType.End)]
    public async Task TheInstructionsAfterTheEndingAreFollowed_AndTheirDelayedAbilityWaitsForTheNextEndStep(
        int seats, StepStateType at)
    {
        using var game = NewGame(seats);
        var alice = game.Alice;
        var spell = new Instant("Last Bow", "{0}");
        var lost = 0;
        game.Script(alice).QueuePriorityAt(at, _ =>
        {
            game.PushSpell(alice, spell,
                new Effect("End the turn", ctx => EndPeriod.RunAsync(ctx, EndedPeriod.Turn)),
                new Effect("Combat has nothing to end", ctx => EndPeriod.RunAsync(ctx, EndedPeriod.CombatPhase)),
                new Effect("At your next end step", () => game.Services.Triggers.RegisterDelayed(
                    new DelayedTriggeredAbility(spell, alice, Triggers.OnStepBegin(alice, StepStateType.End), About.NoObject,
                        effects: [new Effect("Note it", () => lost++)]))));
            return PriorityAction.Pass;
        });
        var steps = Steps(game);

        await game.RunTurnAsync(alice);

        spell.Zone.Should().Be(ZoneType.Exile);
        lost.Should().Be(0);
        steps.Skip(steps.IndexOf(at) + 1).Should().Equal(StepStateType.Cleanup);

        await game.RunTurnAsync(alice, 3);

        lost.Should().Be(1);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AStateTriggerDuringTheProcessWaitsForCleanup(int seats)
    {
        using var game = NewGame(seats);
        var alice = game.Alice;
        var steps = Steps(game);
        var holds = false;
        var resolvedIn = new List<StepStateType>();
        var source = (Card)game.Place(alice, new Artifact("Full Tome", "{0}"));
        game.Services.Triggers.RegisterTriggeredAbility(new TriggeredAbility(source, alice,
            new StateChangeTriggerCondition(() => holds),
            effects: [new Effect("Empty it", () => { holds = false; resolvedIn.Add(steps[^1]); })]));
        // CR 603.8 — it holds during the process: it triggers then and waits for the cleanup step.
        ActivateAt(game, alice, StepStateType.Upkeep, Clock(game, alice, EndedPeriod.Turn,
            new Effect("Fill it", () => holds = true)));

        await game.RunTurnAsync(alice);

        resolvedIn.Should().Equal(StepStateType.Cleanup);
        steps.Should().EndWith([StepStateType.Cleanup, StepStateType.Cleanup]);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheSameScriptEndsInTheSamePositionEveryTime(int seats)
    {
        async Task<string> Play()
        {
            using var game = NewGame(seats);
            var alice = game.Alice;
            var bears = (Permanent)game.Place(alice, "Grizzly Bears");
            game.Script(alice).QueueAttackers(new CombatPlan([new AttackerDeclaration(bears, game.Bob)]));
            ActivateAt(game, alice, StepStateType.DeclareAttackers, Clock(game, alice, EndedPeriod.Turn),
                () => game.PushSpell(game.Bob, new Instant("Shut Out", "{0}")));
            await game.RunTurnAsync(alice);
            await game.RunTurnAsync(alice, 3);
            // Instance ids differ from game to game.
            return Regex.Replace(
                StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount), "#[0-9a-f]+", "");
        }

        (await Play()).Should().Be(await Play());
    }
}
