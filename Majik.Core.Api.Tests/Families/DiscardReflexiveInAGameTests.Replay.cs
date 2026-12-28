using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.Stack;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class DiscardReflexiveInAGameTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SavingDuringTargetChoiceOrWithTheTriggerStackedReplaysItsAnswer(bool stacked)
    {
        const int seed = 41424;
        GameFacade Position()
        {
            var table = LiveTable.CreateWithRepository(EmbeddedCardRepository.Shared,
                [new Seat(Hand: ["Shock"], Battlefield: [Seven]), new Seat(Battlefield: ["Sol Ring"]),
                    new Seat(Battlefield: ["Mind Stone"]), new Seat()]);
            Find(table.Facade, Seven).ClearSummoningSickness();
            return table.Facade;
        }

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = Position();
        using var stop = new CancellationTokenSource();
        var sent = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(p => sent.Writer.TryWrite(p));
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(seed), ct: stop.Token);
        var prompt = await Next(sent);
        var caster = Find(live, Seven);
        while (prompt.TargetsView is null)
        {
            var command = prompt.ChoiceView is { } choice && live.LiveStack.CurrentlyResolving is StackActivation
                ? new ChoiceCommand(choice.Kind, [prompt.Candidates!.Single(c => c.Name == "Shock").InstanceId])
                : prompt.PlayerId == live.Alice.Id && prompt.LegalActions?.ActivatableAbilities
                    .Any(a => a.PermanentInstanceId == caster.InstanceId) == true
                ? new ActivateAbilityCommand(caster.InstanceId, caster.Abilities.OfType<ActivatedAbility>().Single().Id)
                : SnapshotReplayTests.NextCommand(live, prompt);
            prompt = await Answer(live, sent, prompt, command);
        }

        if (stacked) prompt = await ChooseRing(live, sent, prompt);
        var save = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        var expected = await Finish(live, sent, prompt);
        var replayPrompts = Channel.CreateUnbounded<PromptDto>();
        using (DeterministicIdScope.Push(new DeterministicIdSource(seed)))
        using (var replay = await GameFacade.FromSnapshot(save, Position,
            f => f.SubscribePrompts(p => replayPrompts.Writer.TryWrite(p)), stop.Token).WaitAsync(HangGuard.Bound))
        {
            var replayPrompt = await Next(replayPrompts);
            while (replayPrompts.Reader.TryRead(out var later)) replayPrompt = later;
            Assert.Equal(expected, await Finish(replay, replayPrompts, replayPrompt));
        }
        await stop.CancelAsync();
    }

    private static Permanent Find(GameFacade game, string name) => game.Seats
        .SelectMany(seat => seat.Zones.Battlefield.CardsView).OfType<Permanent>().Single(card => card.Name == name);

    private static Task<PromptDto> Next(Channel<PromptDto> prompts) =>
        prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static async Task<PromptDto> Answer(GameFacade game, Channel<PromptDto> prompts, PromptDto prompt, GameCommand command)
    {
        await game.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        return await Next(prompts);
    }

    private static Task<PromptDto> ChooseRing(GameFacade game, Channel<PromptDto> prompts, PromptDto prompt) =>
        Answer(game, prompts, prompt, new ChooseTargetsCommand([Find(game, "Sol Ring").InstanceId]));

    private static async Task<string> Finish(GameFacade game, Channel<PromptDto> prompts, PromptDto prompt)
    {
        if (prompt.TargetsView is not null) prompt = await ChooseRing(game, prompts, prompt);
        var placements = new List<CounterAddedEvent>();
        game.EventBus.Subscribe<CounterAddedEvent>(placements.Add);
        Assert.IsType<TriggeredAbility>(game.LiveStack.Top);
        while (game.LiveStack.Count > 0)
            prompt = await Answer(game, prompts, prompt, new PassPriorityCommand());
        var ring = Find(game, "Sol Ring");
        Assert.Equal(2, ring.Counters.Count(CounterType.Charge));
        Assert.Equal(0, Find(game, "Mind Stone").Counters.Count(CounterType.Charge));
        Assert.Same(ring, Assert.Single(placements).Target);
        return StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);
    }
}
