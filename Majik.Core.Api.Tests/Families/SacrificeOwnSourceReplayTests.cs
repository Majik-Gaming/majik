using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class SacrificeOwnSourceReplayTests
{
    [Fact]
    public async Task StateFiringsThatWaitToBeOrderedSurviveSaveAndReplay()
    {
        const int seed = 139;
        static GameFacade Position() => LiveTable.Create(
            new Seat(Hand: ["Evil Presence"], Battlefield: ["Island", "Swamp", "Dandân", "Sea Serpent"]),
            new Seat(), new Seat(), new Seat()).Facade;
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        var spell = live.Alice.Zones.Hand.CardsView.Single(card => card.Name == "Evil Presence");
        var island = live.Alice.Zones.Battlefield.CardsView.Single(card => card.Name == "Island");
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(seed));
        var current = await Next(live, prompts);
        var cast = false;
        while (!current.ExpectedKinds.Contains(nameof(OrderTriggersCommand)))
        {
            var canCast = !cast && current.PlayerId == live.Alice.Id
                && current.LegalActions?.CastableCardIds.Contains(spell.InstanceId) == true;
            cast |= canCast;
            var command = canCast ? LiveTable.Cast(spell)
                : current.ExpectedKinds.Contains(nameof(ChooseTargetsCommand)) ? new ChooseTargetsCommand([island.InstanceId])
                : current.ExpectedKinds.Contains(nameof(ChooseManaCommand)) ? new ChooseManaCommand([])
                : SnapshotReplayTests.NextCommand(live, current);
            current = await Answer(live, prompts, current, command);
        }

        Assert.True(cast, "The trigger order follows the Island becoming a Swamp.");
        Assert.Contains(live.Alice.Zones.Battlefield.CardsView, card => card == spell);
        var options = current.TriggerOptions!;
        var order = options.Reverse().Select(option => option.TriggerId).ToArray();
        Assert.Equal(2, order.Length);
        var save = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        var expected = await Finish(live, prompts, current);

        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var replayPrompts = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(save, Position,
            facade => facade.SubscribePrompts(p => replayPrompts.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
        var restored = await Next(replay, replayPrompts);
        while (replayPrompts.Reader.TryRead(out var later)) restored = later;
        Assert.Equal(options.Select(option => option.TriggerId),
            restored.TriggerOptions!.Select(option => option.TriggerId));
        Assert.Equal(expected, await Finish(replay, replayPrompts, restored));

        async Task<string> Finish(GameFacade facade, Channel<PromptDto> channel, PromptDto prompt)
        {
            prompt = await Answer(facade, channel, prompt, new OrderTriggersCommand(order));
            Assert.Equal(2, facade.LiveStack.Count);
            Assert.All(facade.LiveStack.GetAll(), item =>
                Assert.Same(facade.Alice, Assert.IsType<TriggeredAbility>(item).Controller));
            while (facade.LiveStack.Count > 0) prompt = await Answer(facade, channel, prompt, new PassPriorityCommand());
            Assert.Contains(facade.Alice.Zones.Battlefield.CardsView, card => card.Name == "Island");
            Assert.Contains(facade.Alice.Zones.Graveyard.CardsView, card => card.Name == "Dandân");
            Assert.Contains(facade.Alice.Zones.Graveyard.CardsView, card => card.Name == "Sea Serpent");
            return StateFingerprint.Of(facade.Seats, facade.LiveStack, facade.Triggers.PendingCount, includeStackIdentity: true);
        }
    }

    private static async Task<PromptDto> Next(GameFacade facade, Channel<PromptDto> channel)
    {
        var prompt = channel.Reader.ReadAsync().AsTask();
        await Task.WhenAny(prompt, facade.FullGameTask!).WaitAsync(HangGuard.Bound);
        Assert.True(prompt.IsCompletedSuccessfully, "The game ended before asking for the next command.");
        return await prompt;
    }

    private static async Task<PromptDto> Answer(GameFacade facade, Channel<PromptDto> channel, PromptDto prompt, GameCommand command)
    {
        await facade.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        return await Next(facade, channel);
    }
}
