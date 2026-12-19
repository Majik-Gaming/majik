using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

public sealed partial class TriggeringObjectDamageInAGameTests
{
    [Fact]
    public async Task AReplayedPositionAndItsForkResolveEachEntryWithItsOwnDealer()
    {
        const int seed = 1207;
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = ReplayPosition();
        var livePrompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(p => livePrompts.Writer.TryWrite(p));
        var bear = (Card)live.Alice.Zones.Hand.CardsView.Single(c => c.Name == "Grizzly Bears");
        var blink = live.Alice.Zones.Hand.CardsView.Single(c => c.Name == "Ephemerate");
        await live.StartFullGameAsync(maxTurns: 1, rng: new GameRandom(seed));
        var prompt = await Until(live, livePrompts, await Next(livePrompts),
            p => p.PlayerId == live.Alice.Id && p.LegalActions?.CastableCardIds.Contains(bear.InstanceId) == true);
        prompt = await Answer(live, livePrompts, prompt, LiveTable.Cast(bear));
        prompt = await Until(live, livePrompts, prompt, p => p.ExpectedKinds.Contains(nameof(ChooseTargetsCommand)));
        var first = bear.Ref;
        prompt = await Answer(live, livePrompts, prompt, new ChooseTargetsCommand([live.Bob.Id]));
        prompt = await Until(live, livePrompts, prompt,
            p => p.PlayerId == live.Alice.Id && p.LegalActions?.CastableCardIds.Contains(blink.InstanceId) == true);
        live.LiveStack.Top.Should().BeOfType<TriggeredAbility>().Which.TriggeringObject!.Object.Should().Be(first);
        prompt = await Answer(live, livePrompts, prompt, LiveTable.Cast(blink));
        prompt = await Until(live, livePrompts, prompt, p => p.ExpectedKinds.Contains(nameof(ChooseTargetsCommand)));
        prompt = await Answer(live, livePrompts, prompt, new ChooseTargetsCommand([bear.InstanceId]));
        prompt = await Until(live, livePrompts, prompt, p => p.ExpectedKinds.Contains(nameof(ChooseTargetsCommand)));
        var second = bear.Ref;
        second.Should().NotBe(first);
        prompt = await Answer(live, livePrompts, prompt, new ChooseTargetsCommand([live.Seats[2].Id]));
        live.LiveStack.Count.Should().Be(2);

        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        var replayPrompts = Channel.CreateUnbounded<PromptDto>();
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var replay = await GameFacade.FromSnapshot(saved, ReplayPosition,
            game => game.SubscribePrompts(p => replayPrompts.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
        var restored = await Next(replayPrompts);
        while (replayPrompts.Reader.TryRead(out var later)) restored = later;

        var fork = SandboxGame.From(replay.Seats, new GameRandom(seed), _ => new ScriptedAgent { PlainAnswers = true },
            replay.LiveStack, replay.Game.Services.TurnState);
        fork.State.IsComplete.Should().BeTrue();
        var forkDamage = new List<DamageDealtEvent>();
        fork.Game.Services.EventBus.Subscribe<DamageDealtEvent>(forkDamage.Add);
        using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync().WaitAsync(HangGuard.Bound);
        AssertDamage(forkDamage);
        replay.Seats.Select(s => s.LifeTotal).Should().Equal(20, 20, 20);

        await ResolveAndCheck(live, livePrompts, prompt);
        await ResolveAndCheck(replay, replayPrompts, restored);

        void AssertDamage(IReadOnlyList<DamageDealtEvent> damage)
        {
            damage.Select(e => (e.ExplicitSource?.Object, e.TargetPlayer?.Id, e.Amount)).Should()
                .Equal((second, live.Seats[2].Id, Damage), (first, live.Bob.Id, Damage));
            damage.Should().OnlyContain(e => e.SourceCard!.InstanceId == bear.InstanceId);
        }

        async Task ResolveAndCheck(GameFacade game, Channel<PromptDto> prompts, PromptDto current)
        {
            var damage = new List<DamageDealtEvent>();
            game.Game.Services.EventBus.Subscribe<DamageDealtEvent>(damage.Add);
            while (game.LiveStack.Count > 0)
                current = await Answer(game, prompts, current, new PassPriorityCommand());
            AssertDamage(damage);
            game.Seats.Select(s => s.LifeTotal).Should().Equal(20, 18, 18);
        }
    }

    private static GameFacade ReplayPosition()
    {
        var table = LiveTable.Create(new Seat(Hand: ["Grizzly Bears", "Ephemerate"],
            Battlefield: ["Forest", "Wastes", "Plains", "Plains"]), new Seat(), new Seat());
        var enters = new TriggerDef.ObjectEnters(TriggerPlayer.You, ObjectFilter.Is(CardType.Creature), Another: true);
        table.PlaceBuilt(table.Alice, TargetingBearer(table.Alice, enters));
        return table.Facade;
    }

    private static Task<PromptDto> Next(Channel<PromptDto> queue) => queue.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static async Task<PromptDto> Answer(GameFacade game, Channel<PromptDto> queue, PromptDto prompt, GameCommand command)
    {
        await game.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        return await Next(queue);
    }

    private static async Task<PromptDto> Until(GameFacade game, Channel<PromptDto> queue, PromptDto prompt,
        Func<PromptDto, bool> stop)
    {
        while (!stop(prompt))
        {
            var answer = prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand)) ? (GameCommand)new ChooseManaCommand([])
                : SnapshotReplayTests.NextCommand(game, prompt);
            prompt = await Answer(game, queue, prompt, answer);
        }
        return prompt;
    }
}
