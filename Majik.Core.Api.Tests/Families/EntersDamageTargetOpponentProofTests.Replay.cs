using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.TestSupport;
using Xunit;
using static Majik.Core.Api.Tests.Families.EntersDamageTargetOpponentLinesInAGameTests;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class EntersDamageTargetOpponentProofTests
{
    [Fact]
    public async Task ForksCanChooseDifferentOpponentsWhileTheTriggerWaits()
    {
        using var live = new TestGame(carol: new());
        await live.EnterAsync(live.Alice, Backwoods);
        var fork = Fork(live.Players, live.Services.Stack, live.Services.TurnState, targetSeat: 1);
        var nested = Fork(fork.State.Players, fork.Game.Services.Stack, fork.State.TurnState, targetSeat: 2);

        using (nested.Driver.Open()) await nested.Driver.PriorityRoundAsync().WaitAsync(HangGuard.Bound);
        nested.State.Players.Select(p => p.LifeTotal).Should().Equal(20, 20, 19);
        fork.Game.Services.Triggers.PendingCount.Should().Be(1);
        fork.State.Players.Select(p => p.LifeTotal).Should().Equal(20, 20, 20);

        using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync().WaitAsync(HangGuard.Bound);
        fork.State.Players.Select(p => p.LifeTotal).Should().Equal(20, 19, 20);
        live.Services.Triggers.PendingCount.Should().Be(1);
        live.Players.Select(p => p.LifeTotal).Should().Equal(20, 20, 20);

        static SandboxGame Fork(IReadOnlyList<Player> players, Majik.Core.Stack.Stack stack, TurnState? turn, int targetSeat)
        {
            ScriptedAgent? chooser = null;
            var copy = SandboxGame.From(players, new GameRandom(6489), player =>
            {
                var agent = new ScriptedAgent { PlainAnswers = true };
                if (player.Id == players[0].Id) chooser = agent;
                return agent;
            }, stack, turn);
            chooser!.QueueTargets([copy.State.Players[targetSeat]]);
            return copy;
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SaveAndReplayPreserveTheDesertAndItsTarget(bool stacked)
    {
        const int seed = 6489;
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = ReplayPosition();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        var pending = await PlayDesert(live, prompts, seed);
        if (stacked) pending = await Answer(live, prompts, pending, new ChooseTargetsCommand([live.Seats[2].Id]));
        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;

        var repeated = Channel.CreateUnbounded<PromptDto>();
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var replay = await GameFacade.FromSnapshot(saved, ReplayPosition,
            game => game.SubscribePrompts(p => repeated.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
        var restored = await Next(repeated);
        while (repeated.Reader.TryRead(out var later)) restored = later;
        restored.PlayerId.Should().Be(pending.PlayerId);
        restored.ExpectedKinds.Should().Equal(pending.ExpectedKinds);
        (restored.PlayerCandidates ?? []).Select(c => c.Id)
            .Should().Equal((pending.PlayerCandidates ?? []).Select(c => c.Id));

        (await Finish(replay, repeated, restored)).Should().Be(await Finish(live, prompts, pending));

        async Task<string> Finish(GameFacade facade, Channel<PromptDto> queue, PromptDto prompt)
        {
            var hits = new List<DamageDealtEvent>();
            facade.Game.Services.EventBus.Subscribe<DamageDealtEvent>(hits.Add);
            if (!stacked) prompt = await Answer(facade, queue, prompt, new ChooseTargetsCommand([facade.Seats[2].Id]));
            var trigger = facade.LiveStack.Top.Should().BeOfType<TriggeredAbility>().Which;
            var card = (Card)trigger.Source;
            trigger.SourceObject.Should().Be(card.Ref);
            trigger.ChosenTargets.Single().Should().Equal(facade.Seats[2]);

            var parent = Fork(facade.Seats, facade.LiveStack);
            var nested = Fork(parent.State.Players, parent.Game.Services.Stack);
            var copied = nested.Game.Services.Stack.Top.Should().BeOfType<TriggeredAbility>().Which;
            copied.SourceObject.Should().Be(card.Ref);
            copied.ChosenTargets.Single().Should().Equal(nested.State.Players[2]);
            using (nested.Driver.Open()) await nested.Driver.PriorityRoundAsync().WaitAsync(HangGuard.Bound);
            nested.State.Players.Select(p => p.LifeTotal).Should().Equal(20, 20, 19);
            parent.State.Players[2].LifeTotal.Should().Be(20);
            facade.Seats[2].LifeTotal.Should().Be(20);

            while (facade.LiveStack.Count > 0) prompt = await Answer(facade, queue, prompt, new PassPriorityCommand());
            facade.Seats.Select(p => p.LifeTotal).Should().Equal(20, 20, 19);
            var hit = hits.Should().ContainSingle().Which;
            hit.SourceCard.Should().BeSameAs(card);
            hit.TargetPlayer.Should().BeSameAs(facade.Seats[2]);
            hit.Amount.Should().Be(1);
            return StateFingerprint.Of(facade.Seats, facade.LiveStack, facade.Triggers.PendingCount);
        }

        static SandboxGame Fork(IReadOnlyList<Majik.Core.Players.Player> players, Majik.Core.Stack.Stack stack) =>
            SandboxGame.From(players, new GameRandom(seed), _ => new ScriptedAgent { PlainAnswers = true }, liveStack: stack);
    }

    [Fact]
    public async Task TheTargetPromptIsReissuedWhenAnOfferedOpponentConcedes()
    {
        const int seed = 6490;
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = ReplayPosition();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        var pending = await PlayDesert(live, prompts, seed);
        pending.PlayerCandidates!.Select(c => c.Id).Should().BeEquivalentTo([live.Bob.Id, live.Seats[2].Id]);

        await live.ConcedeAsync(live.Seats[2].Id).WaitAsync(HangGuard.Bound);

        var renewed = await Next(prompts);
        renewed.ExpectedKinds.Should().Contain(nameof(ChooseTargetsCommand));
        renewed.PlayerCandidates!.Select(c => c.Id).Should().Equal(live.Bob.Id);
        var priority = await Answer(live, prompts, renewed, new ChooseTargetsCommand([live.Bob.Id]));
        while (live.LiveStack.Count > 0)
            priority = await Answer(live, prompts, priority, new PassPriorityCommand());
        live.Seats.Select(p => p.LifeTotal).Should().Equal(20, 19, 20);
    }

    private static GameFacade ReplayPosition() => LiveTable.Create(new Seat(Hand: [Backwoods]), new Seat(), new Seat()).Facade;

    private static async Task<PromptDto> PlayDesert(GameFacade facade, Channel<PromptDto> prompts, int seed)
    {
        var land = facade.Alice.Zones.Hand.CardsView.Single(c => c.Name == Backwoods);
        await facade.StartFullGameAsync(maxTurns: 2, rng: new GameRandom(seed));
        var prompt = await Next(prompts);
        while (!prompt.ExpectedKinds.Contains(nameof(ChooseTargetsCommand)))
            prompt = await Answer(facade, prompts, prompt, prompt.LegalActions?.PlayableLandIds.Contains(land.InstanceId) == true
                ? new PlayLandCommand(land.InstanceId)
                : SnapshotReplayTests.NextCommand(facade, prompt));
        return prompt;
    }

    private static Task<PromptDto> Next(Channel<PromptDto> queue) => queue.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static async Task<PromptDto> Answer(GameFacade facade, Channel<PromptDto> queue, PromptDto prompt, GameCommand command)
    {
        await facade.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        return await Next(queue);
    }
}
