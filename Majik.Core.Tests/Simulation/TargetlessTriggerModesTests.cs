using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Decisions;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.Stack;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Simulation;

public sealed class TargetlessTriggerModesTests
{
    private static EffectDef.Modal ChooseOne() => new(1, 1, Seq.Of(
        new ModeDef("Gain 3 life.", default, new EffectDef.GainLife(new QuantityDef.Fixed(3))),
        new ModeDef("Draw a card.", default, new EffectDef.Draw(new QuantityDef.Fixed(1)))));

    private static Permanent Bearer(TestGame game) => game.Place(game.Alice,
        (Permanent)DefinitionBuild.Build(CardDefinition.Creature("Fixture Bearer", "{1}", 2, 2)
            .WithAbility(new TriggeredAbilityDef(new TriggerDef.DiesSelf(), ChooseOne())).Build(), game.Alice));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheSoleLegalModeIsOfferedAndCanBeDeclinedWhenOptional(bool optional)
    {
        using var game = new TestGame();
        var destroy = new ModeDef("Destroy target artifact.", Seq.Of(TargetSpec.Artifact()),
            new EffectDef.Destroy(new Affected.Target(0)));
        var gain = ChooseOne().Modes[0];
        var modal = new EffectDef.Modal(optional ? 0 : 1, 1, Seq.Of(destroy, gain));
        var source = game.Place(game.Alice,
            (Permanent)DefinitionBuild.Build(CardDefinition.Creature("Fixture Bearer", "{1}", 2, 2)
                .WithAbility(new TriggeredAbilityDef(new TriggerDef.DiesSelf(), modal)).Build(), game.Alice));
        var log = new DecisionLog();
        log.Attach(game.Game);
        var script = game.Script(game.Alice);
        if (optional) script.QueueModes();
        else script.QueueMode(1);

        game.Leave(source, ZoneType.Graveyard);
        await Announce(game);

        var offer = Assert.Single(log.Entries.Select(record => record.Decision).OfType<ChooseOption>());
        offer.Options.Should().Equal(destroy.Text, gain.Text);
        offer.Unavailable![0].Should().StartWith("No legal target");
        offer.Unavailable[1].Should().BeNull();
        offer.Check([0]).Should().NotBe(DecisionCheck.Legal);
        offer.Check([1]).Should().Be(DecisionCheck.Legal);
        if (optional)
            game.Services.Stack.IsEmpty.Should().BeTrue("CR 700.2b removes the ability when no mode is chosen");
        else
        {
            var entry = Assert.Single(game.Services.Stack.TargetableEntries().OfType<StackEntry>());
            var trigger = Assert.IsType<TriggeredAbility>(entry.Object);
            trigger.ModeOfEntry(entry.EntryId)!.Value.Choice.Should().Equal(1);
        }
        await game.ResolveAsync();
        Outcome(game.Alice).Should().Be((optional ? 20 : 23, 0));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NoUnansweredModeReachesTheStack(bool synchronous)
    {
        using var game = new TestGame();
        var source = Bearer(game);
        game.Leave(source, ZoneType.Graveyard);
        game.Services.Triggers.PendingCount.Should().Be(1);

        if (synchronous) game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
        else await game.Services.Triggers.PutPendingTriggersOnStackAsync(game.Alice,
            new Dictionary<Player, IPlayerAgent>(), game.Context());

        game.Services.Triggers.PendingCount.Should().Be(0);
        game.Services.Stack.IsEmpty.Should().BeTrue("CR 603.3c removes a modal trigger without an announced choice");
    }

    [Theory]
    [InlineData(0, 20, 1)]
    [InlineData(1, 23, 0)]
    public async Task CounteringEitherRepeatedEntryPreservesTheOtherEntriesChoice(int countered, int life, int cards)
    {
        using var game = new TestGame(alice: new(Deck: ["Forest", "Swamp"]));
        var resolved = new List<ModalResolution>();
        game.Game.ProofObservers = new(Modal: resolved.Add);
        var trigger = Bearer(game).Abilities.OfType<TriggeredAbility>().Single();
        game.Services.Triggers.EnqueuePending(trigger);
        game.Services.Triggers.EnqueuePending(trigger);
        QueueModes(game.Script(game.Alice), 0, 1);
        await Announce(game);

        var stack = game.Services.Stack;
        var ids = stack.GetEntryIds();
        ids.Should().HaveCount(2).And.OnlyHaveUniqueItems();
        stack.Remove(new StackEntry(stack.GetAll()[countered], ids[countered])).Should().BeTrue();
        await game.ResolveAsync();

        game.Alice.LifeTotal.Should().Be(life);
        game.Alice.Zones.Hand.Count.Should().Be(cards);
        resolved.Should().ContainSingle().Which.Modes.Should().Equal(1 - countered);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task NestedForksCarryRepeatedOccurrencesAtEitherLocation(bool stacked, bool supplied)
    {
        using var live = new TestGame(alice: new(Deck: ["Forest", "Island"]), carol: new());
        var trigger = Bearer(live).Abilities.OfType<TriggeredAbility>().Single();
        live.Services.Triggers.EnqueuePending(trigger);
        live.Services.Triggers.EnqueuePending(trigger);
        var waitingIds = live.Services.Triggers.WaitingOrDelayed.Cast<TriggeredAbility>()
            .Select(firing => (firing.Id, firing.ReplayTriggerSlot)).ToArray();
        waitingIds.Select(identity => identity.Id).Should().OnlyHaveUniqueItems();
        QueueModes(live.Script(live.Alice), 0, 1);
        if (stacked) await Announce(live);

        var (fork, forkAgent) = Fork(live.Game, supplied);
        var (child, childAgent) = Fork(fork.Game, supplied);
        foreach (var copy in new[] { fork, child })
        {
            copy.State.IsComplete.Should().BeTrue();
            if (stacked)
            {
                var entries = copy.Game.Services.Stack;
                var ids = entries.GetEntryIds();
                ids.Should().Equal(live.Services.Stack.GetEntryIds());
                var firings = entries.GetAll().Cast<TriggeredAbility>().ToArray();
                for (var index = 0; index < firings.Length; index++)
                {
                    firings[index].ModeOfEntry(ids[index])!.Value.Choice.Should().Equal(index);
                    (firings[index].Id, firings[index].ReplayTriggerSlot).Should().Be(waitingIds[index]);
                }
            }
            else copy.Game.Services.Triggers.WaitingOrDelayed.Cast<TriggeredAbility>()
                .Select(ability => (ability.Id, ability.ReplayTriggerSlot)).Should().Equal(waitingIds);
        }

        QueueModes(forkAgent, 0, 0);
        QueueModes(childAgent, 1, 1);
        using (child.Driver.Open()) await child.Driver.PriorityRoundAsync();
        using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync();
        Outcome(live.Alice).Should().Be((20, 0));
        Outcome(child.Game.Players[0]).Should().Be(stacked ? (23, 1) : (20, 2));
        Outcome(fork.Game.Players[0]).Should().Be(stacked ? (23, 1) : (26, 0));
        await live.ResolveAsync();
        Outcome(live.Alice).Should().Be((23, 1));
    }

    [Fact]
    public async Task SimultaneousDeathsAskTheControllersCapturedBeforeTheMove()
    {
        using var game = new TestGame(alice: new(), bob: new(Deck: ["Forest"]), carol: new());
        var stolen = Bearer(game);
        var owned = Bearer(game);
        game.Services.Effects.Register(ControlEffects.Gain(stolen, game.Bob));
        game.Services.Zones.MoveCardsTo([new ZoneMove(stolen, ZoneType.Graveyard), new ZoneMove(owned, ZoneType.Graveyard)]);
        game.Script(game.Alice).QueueMode(0);
        game.Script(game.Bob).QueueMode(1);
        await Announce(game);

        game.Services.Stack.GetAll().Select(entry => entry.Controller).Should().Equal(game.Alice, game.Bob);
        await game.ResolveAsync();
        Outcome(game.Alice).Should().Be((23, 0));
        Outcome(game.Bob).Should().Be((20, 1));
        Outcome(game.Carol).Should().Be((20, 0));
    }

    [Theory]
    [InlineData(false, false, false, false, false)]
    [InlineData(false, true, false, false, false)]
    [InlineData(true, false, false, false, false)]
    [InlineData(true, true, false, false, false)]
    [InlineData(true, true, true, false, false)]
    [InlineData(true, true, false, true, false)]
    [InlineData(true, true, false, true, true)]
    public async Task ARepeatedTriggerKeepsEachCapturedControllerInApnapOrder(
        bool bobActive, bool bobHasAgent, bool returned, bool twiceForBob, bool reverseBob)
    {
        using var live = new TestGame(alice: new(Deck: ["Forest"]), bob: new(Deck: ["Island", "Swamp"]), carol: new());
        var bearer = Bearer(live);
        var trigger = bearer.Abilities.OfType<TriggeredAbility>().Single();
        var firstSource = bearer.Ref;
        live.Services.Triggers.EnqueuePending(trigger);
        if (returned)
        {
            live.Leave(bearer, ZoneType.Hand);
            live.Services.Zones.MoveCard(bearer, ZoneType.Hand, ZoneType.Battlefield, live.Bob);
        }
        else live.Services.Effects.Register(ControlEffects.Gain(bearer, live.Bob));
        var secondSource = bearer.Ref;
        live.Services.Triggers.EnqueuePending(trigger);
        if (twiceForBob) live.Services.Triggers.EnqueuePending(trigger);
        var identities = live.Services.Triggers.WaitingOrDelayed.Cast<TriggeredAbility>()
            .Select(firing => (firing.Id, firing.Timestamp, firing.ReplayTriggerSlot)).ToArray();
        identities.Select(identity => identity.Id).Should().OnlyHaveUniqueItems();
        var active = bobActive ? live.Bob : live.Alice;
        live.SetTurn(active);

        var (fork, _) = Fork(live.Game, supplied: false);
        var (child, _) = Fork(fork.Game, supplied: true);
        fork.State.IsComplete.Should().BeTrue();
        child.State.IsComplete.Should().BeTrue();
        var liveIds = await Play(live.Game, live.Context(active), live.ResolveAsync);
        using (fork.Driver.Open())
        {
            var copiedActive = fork.State.PlayerFor(active);
            var ids = await Play(fork.Game, fork.Driver.ContextFor(copiedActive), () => fork.Driver.PriorityRoundAsync());
            ids.Should().Equal(liveIds);
        }
        using (child.Driver.Open())
        {
            var copiedActive = child.State.PlayerFor(fork.State.PlayerFor(active));
            var ids = await Play(child.Game, child.Driver.ContextFor(copiedActive), () => child.Driver.PriorityRoundAsync());
            ids.Should().Equal(liveIds);
        }

        async Task<IReadOnlyList<Guid>> Play(Majik.Core.Game.Game game, GameContext context, Func<Task> resolve)
        {
            var alice = game.Players.Single(seat => seat.Id == live.Alice.Id);
            var bob = game.Players.Single(seat => seat.Id == live.Bob.Id);
            var waiting = game.Services.Triggers.WaitingOrDelayed.OfType<TriggeredAbility>().ToArray();
            waiting.Select(firing => (firing.Id, firing.Timestamp, firing.ReplayTriggerSlot)).Should().Equal(identities);

            int[] bobOrder = !bobHasAgent ? [] : !twiceForBob ? [1] : reverseBob ? [2, 1] : [1, 2];
            var aliceAgent = new ScriptedAgent { PlainAnswers = true };
            aliceAgent.QueueMode(0);
            var agents = new Dictionary<Player, IPlayerAgent> { [alice] = aliceAgent };
            if (bobHasAgent)
            {
                var bobAgent = new ScriptedAgent { PlainAnswers = true };
                if (twiceForBob) bobAgent.QueueTriggerOrder(bobOrder.Select(index => waiting[index]).ToArray());
                foreach (var index in bobOrder) bobAgent.QueueMode(index == 1 ? 1 : 0);
                agents.Add(bob, bobAgent);
            }
            await game.Services.Triggers.PutPendingTriggersOnStackAsync(bobActive ? bob : alice, agents, context);

            int[] ordered = bobActive ? [.. bobOrder, 0] : [0, .. bobOrder];
            var stack = game.Services.Stack;
            var entries = stack.GetAll().Cast<TriggeredAbility>().ToArray();
            var entryIds = stack.GetEntryIds();
            entries.Select(entry => entry.Controller).Should().Equal(ordered.Select(index => index == 0 ? alice : bob));
            entryIds.Should().OnlyHaveUniqueItems();
            entryIds.Should().Equal(ordered.Select(index => identities[index].Id));
            for (var index = 0; index < entries.Length; index++)
            {
                var firing = ordered[index];
                entries[index].ModeOfEntry(entryIds[index])!.Value.Choice.Should().Equal(firing == 1 ? 1 : 0);
                entries[index].SourceObjectOf(entryIds[index]).Should().Be(firing == 0 ? firstSource : secondSource);
            }
            await resolve();
            Outcome(alice).Should().Be((23, 0));
            Outcome(bob).Should().Be(bobHasAgent ? (twiceForBob ? 23 : 20, 1) : (20, 0));
            return entryIds;
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ModesFollowTheOrderedIncarnationInLivePlayAndWaitingForks(bool returnedFirst)
    {
        using var live = new TestGame(alice: new(Deck: ["Forest"]), bob: new(), carol: new());
        var mode = new EffectDef.Modal(1, 1, Seq.Of(
            new ModeDef("Put a +1/+1 counter on this creature.", default,
                new EffectDef.PutCounters(new Affected.ThisObject(), CounterType.PlusOnePlusOne, 1)),
            new ModeDef("Draw a card.", default, new EffectDef.Draw(new QuantityDef.Fixed(1)))));
        var bearer = live.Place(live.Alice, (Permanent)DefinitionBuild.Build(
            CardDefinition.Creature("Fixture Returning Bearer", "{1}", 2, 2)
                .WithAbility(new TriggeredAbilityDef(new TriggerDef.DiesSelf(), mode)).Build(), live.Alice));
        var trigger = bearer.Abilities.OfType<TriggeredAbility>().Single();
        var departed = bearer.Ref;
        live.Services.Triggers.EnqueuePending(trigger);
        live.Leave(bearer, ZoneType.Hand);
        live.Services.Zones.MoveCard(bearer, ZoneType.Hand, ZoneType.Battlefield, live.Alice);
        var returned = bearer.Ref;
        returned.Should().NotBe(departed);
        live.Services.Triggers.EnqueuePending(trigger);

        var (fork, forkAgent) = Fork(live.Game, supplied: false);
        var (child, childAgent) = Fork(fork.Game, supplied: true);
        await Play(live.Game, live.Script(live.Alice), live.Context(), live.ResolveAsync);
        foreach (var (copy, agent) in new[] { (fork, forkAgent), (child, childAgent) })
        {
            copy.State.IsComplete.Should().BeTrue();
            using (copy.Driver.Open())
                await Play(copy.Game, agent, copy.Driver.ContextFor(copy.Game.Players[0]), () => copy.Driver.PriorityRoundAsync());
        }

        async Task Play(Majik.Core.Game.Game game, ScriptedAgent agent, GameContext context, Func<Task> resolve)
        {
            var alice = game.Players[0];
            var source = alice.Zones.Battlefield.GetCards().OfType<Permanent>().Single(card => card.Name == bearer.Name);
            var pending = game.Services.Triggers.WaitingOrDelayed.ToArray();
            pending.Should().HaveCount(2);
            agent.QueueTriggerOrder(returnedFirst ? pending.Reverse().ToArray() : pending);
            QueueModes(agent, 0, 1);
            await game.Services.Triggers.PutPendingTriggersOnStackAsync(alice,
                new Dictionary<Player, IPlayerAgent> { [alice] = agent }, context);

            var stack = game.Services.Stack;
            var entries = stack.GetAll().Cast<TriggeredAbility>().Zip(stack.GetEntryIds()).ToArray();
            entries.Select(entry => (
                Source: entry.First.SourceObjectOf(entry.Second),
                Mode: entry.First.ModeOfEntry(entry.Second)!.Value.Choice.Single())).Should().Equal(
                    (returnedFirst ? returned : departed, 0), (returnedFirst ? departed : returned, 1));
            await resolve();
            alice.Zones.Hand.Count.Should().Be(1);
            source.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(returnedFirst ? 1 : 0);
        }
    }

    [Fact]
    public async Task AnOldModeCannotBeRecoveredAfterTheStackIsCleared()
    {
        using var game = new TestGame();
        var trigger = Bearer(game).Abilities.OfType<TriggeredAbility>().Single();
        game.Services.Triggers.EnqueuePending(trigger);
        game.Script(game.Alice).QueueMode(1);
        await Announce(game);
        var stack = game.Services.Stack;
        var entryId = stack.TopEntryId!.Value;
        var firing = (TriggeredAbility)stack.Top!;
        firing.ModeOfEntry(entryId).Should().NotBeNull();
        game.Services.Stack.Clear();
        firing.ModeOfEntry(entryId).Should().BeNull();

        firing.SetChosenModes([0]);
        var repush = () => stack.Push(firing);
        repush.Should().Throw<InvalidOperationException>();

        var putWithoutMode = () => game.Services.Stack.Push(trigger);
        putWithoutMode.Should().Throw<InvalidOperationException>();
        game.Services.Stack.IsEmpty.Should().BeTrue();
        game.Services.Triggers.EnqueuePending(trigger);
        game.Script(game.Alice).QueueMode(0);
        await Announce(game);
        await game.ResolveAsync();
        Outcome(game.Alice).Should().Be((23, 0));
    }

    [Fact]
    public void RejectsUnsupportedFramesAndMalformedChoices()
    {
        using var game = new TestGame();
        var bearer = Bearer(game);
        var when = new TriggerDef.DiesSelf();
        var modal = ChooseOne();
        var dependent = new ModeDef("Destroy target creature and another target creature.",
            Seq.Of(TargetSpec.Creature(), TargetSpec.Creature().DistinctFrom(0)),
            new EffectDef.Destroy(new Affected.Target(1)));
        TriggeredAbilityDef[] unsupported =
        [
            new(when, modal, Seq.Of(TargetSpec.Creature())),
            new(when, new EffectDef.Modal(1, 1, Seq.Of(dependent, modal.Modes[1]))),
            new(when, modal) { Optional = true },
            new(when, new EffectDef.Modal(1, 1, Seq.Of(new ModeDef("Choose again.", default, modal), modal.Modes[1]))),
        ];
        foreach (var frame in unsupported)
        {
            var build = () => frame.Build(bearer, game.Alice);
            build.Should().Throw<InvalidOperationException>();
        }
        var trigger = bearer.Abilities.OfType<TriggeredAbility>().Single();
        foreach (int[] choice in new[] { Array.Empty<int>(), [-1], [2], [0, 1] })
        {
            var announce = () => trigger.SetChosenModes(choice);
            announce.Should().Throw<ArgumentException>();
        }
        var chooseBoth = (TriggeredAbility)new TriggeredAbilityDef(when, new EffectDef.Modal(1, 2, modal.Modes))
            .Build(bearer, game.Alice);
        var repeat = () => chooseBoth.SetChosenModes([0, 0]);
        repeat.Should().Throw<ArgumentException>();
    }

    private static (int Life, int Hand) Outcome(Player seat) => (seat.LifeTotal, seat.Zones.Hand.Count);

    private static Task<bool> Announce(TestGame game) => game.Services.Triggers.PutPendingTriggersOnStackAsync(game.Alice,
        game.Players.ToDictionary(seat => seat, seat => (IPlayerAgent)game.Script(seat)), game.Context());

    private static void QueueModes(ScriptedAgent agent, int first, int second)
    {
        agent.QueueMode(first);
        agent.QueueMode(second);
    }

    private static (SandboxGame Game, ScriptedAgent Agent) Fork(Majik.Core.Game.Game game, bool supplied)
    {
        var agents = new Dictionary<Guid, ScriptedAgent>();
        var fork = SandboxGame.From(game.Players, new GameRandom(1),
            seat => agents[seat.Id] = new ScriptedAgent { PlainAnswers = true },
            supplied ? game.Services.Stack : null, game.Services.TurnState, game.Services.Cards);
        return (fork, agents[game.Players[0].Id]);
    }
}
