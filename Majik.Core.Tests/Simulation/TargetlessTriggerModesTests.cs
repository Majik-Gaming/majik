using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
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
        stack.Remove(new StackEntry(trigger, ids[countered])).Should().BeTrue();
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
                    firings[index].Id.Should().Be(trigger.Id);
                    firings[index].ReplayTriggerSlot.Should().Be(trigger.ReplayTriggerSlot);
                }
            }
            else copy.Game.Services.Triggers.WaitingOrDelayed.Select(ability => ability.Id).Should().Equal(trigger.Id, trigger.Id);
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
    [InlineData(false, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, false, false)]
    [InlineData(true, true, false)]
    [InlineData(true, true, true)]
    public async Task ARepeatedTriggerKeepsEachCapturedControllerInApnapOrder(bool bobActive, bool bobHasAgent, bool returned)
    {
        using var live = new TestGame(alice: new(Deck: ["Forest"]), bob: new(Deck: ["Island", "Swamp"]), carol: new());
        var bearer = Bearer(live);
        var trigger = bearer.Abilities.OfType<TriggeredAbility>().Single();
        var identity = (trigger.Id, trigger.Timestamp, trigger.ReplayTriggerSlot);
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
            waiting.Should().HaveCount(2);
            waiting.Select(firing => (firing.Id, firing.Timestamp, firing.ReplayTriggerSlot)).Should().Equal(identity, identity);

            var aliceAgent = new ScriptedAgent { PlainAnswers = true };
            aliceAgent.QueueMode(0);
            var agents = new Dictionary<Player, IPlayerAgent> { [alice] = aliceAgent };
            if (bobHasAgent)
            {
                var bobAgent = new ScriptedAgent { PlainAnswers = true };
                QueueModes(bobAgent, 1, 1);
                agents.Add(bob, bobAgent);
            }
            await game.Services.Triggers.PutPendingTriggersOnStackAsync(bobActive ? bob : alice, agents, context);

            Player[] ordered = !bobHasAgent ? [alice] : bobActive ? [bob, alice] : [alice, bob];
            var stack = game.Services.Stack;
            var entries = stack.GetAll().Cast<TriggeredAbility>().ToArray();
            var entryIds = stack.GetEntryIds();
            entries.Select(entry => entry.Controller).Should().Equal(ordered);
            entryIds.Should().OnlyHaveUniqueItems();
            entryIds[0].Should().Be(identity.Id);
            for (var index = 0; index < entries.Length; index++)
            {
                var isFirst = ReferenceEquals(entries[index].Controller, alice);
                entries[index].ModeOfEntry(entryIds[index])!.Value.Choice.Should().Equal(isFirst ? 0 : 1);
                entries[index].SourceObjectOf(entryIds[index]).Should().Be(isFirst ? firstSource : secondSource);
            }
            await resolve();
            Outcome(alice).Should().Be((23, 0));
            Outcome(bob).Should().Be(bobHasAgent ? (20, 1) : (20, 0));
            return entryIds;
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
        var entryId = game.Services.Stack.TopEntryId!.Value;
        trigger.ModeOfEntry(entryId).Should().NotBeNull();
        game.Services.Stack.Clear();
        trigger.ModeOfEntry(entryId).Should().BeNull();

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
        var targeted = new ModeDef("Destroy target creature.", Seq.Of(TargetSpec.Creature()),
            new EffectDef.Destroy(new Affected.Target(0)));
        TriggeredAbilityDef[] unsupported =
        [
            new(when, new EffectDef.Modal(1, 2, modal.Modes)),
            new(when, modal, Seq.Of(TargetSpec.Creature())),
            new(when, new EffectDef.Modal(1, 1, Seq.Of(targeted, modal.Modes[1]))),
            new(when, modal) { Optional = true },
            new(when, modal) { If = new ConditionDef.YouControl(ObjectFilter.Any) },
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
