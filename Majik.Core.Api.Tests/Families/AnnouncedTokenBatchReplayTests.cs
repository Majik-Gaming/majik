using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class AnnouncedTokenBatchReplayTests
{
    private const int Seed = 10731;
    private const string Name = "Grand Crescendo";

    [Fact]
    public async Task TheSavedXChoiceReplaysAndCanForkToZeroOrConcession()
    {
        using var live = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var watching = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(Seed));
        var card = live.Alice.Zones.Hand.CardsView.Single(card => card.Name == Name);
        var prompt = await Next(prompts);
        while (prompt.LegalActions?.CastableCardIds.Contains(card.InstanceId) != true)
            prompt = await Answer(live, prompts, prompt, SnapshotReplayTests.NextCommand(live, prompt));
        var ask = await Answer(live, prompts, prompt, LiveTable.Cast(card));
        Assert.Contains(nameof(ChooseXCommand), ask.ExpectedKinds);
        Assert.Equal(2, ask.MaxX);
        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;

        var expected = await Finish(live, prompts, ask, 2);
        foreach (var x in new[] { 2, 0 })
        {
            var replayPrompts = Channel.CreateUnbounded<PromptDto>();
            using var replay = await GameFacade.FromSnapshot(saved, Position,
                facade => facade.SubscribePrompts(p => replayPrompts.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
            var remembered = await Next(replayPrompts);
            while (replayPrompts.Reader.TryRead(out var later)) remembered = later;
            Assert.Equal(ask.MaxX, remembered.MaxX);
            var result = await Finish(replay, replayPrompts, remembered, x);
            if (x == 2)
            {
                Assert.Equal(expected.Fingerprint, result.Fingerprint);
                Assert.Equal(expected.Entries, result.Entries);
            }
            else Assert.Empty(result.Entries);
        }

        var departurePrompts = Channel.CreateUnbounded<PromptDto>();
        using var resigned = await GameFacade.FromSnapshot(saved, Position,
            facade => facade.SubscribePrompts(p => departurePrompts.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
        var pending = await Next(departurePrompts);
        while (departurePrompts.Reader.TryRead(out var nextDeparturePrompt)) pending = nextDeparturePrompt;
        Assert.Contains(nameof(ChooseXCommand), pending.ExpectedKinds);
        await resigned.ConcedeAsync(resigned.Alice.Id).WaitAsync(HangGuard.Bound);
        Assert.NotEqual(resigned.Alice.Id, (await Next(departurePrompts)).PlayerId);
        Assert.Empty(resigned.LiveStack.BeingCast);
        Assert.DoesNotContain(resigned.Alice.Zones.Battlefield.CardsView, card => card is Permanent { IsToken: true });
    }

    private static async Task<(string Fingerprint, Guid[] Entries)> Finish(
        GameFacade game, Channel<PromptDto> prompts, PromptDto ask, int x)
    {
        var entered = new List<Guid>();
        game.EventBus.Subscribe<CardMovedEvent>(move =>
        {
            if (move.ToZone == ZoneType.Battlefield && move.Card is Permanent { IsToken: true } token)
                entered.Add(token.InstanceId);
        });
        var prompt = await Answer(game, prompts, ask, new ChooseXCommand(x));
        if (prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand)))
            prompt = await Answer(game, prompts, prompt, new ChooseManaCommand([]));
        Assert.False(game.LiveStack.IsEmpty);
        while (!game.LiveStack.IsEmpty)
            prompt = await Answer(game, prompts, prompt, new PassPriorityCommand());

        Assert.Equal(x, entered.Count);
        var team = game.Alice.Zones.Battlefield.CardsView.OfType<Permanent>().Where(card => card.IsEffectivelyCreature()).ToArray();
        Assert.Equal(x + 1, team.Length);
        Assert.All(team, card => Assert.True(CombatAbilities.HasIndestructible(card)));
        return (StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount), entered.ToArray());
    }

    private static GameFacade Position()
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        return LiveTable.Create(new Seat(Hand: [Name], Battlefield: ["Grizzly Bears", "Plains", "Plains", "Plains", "Plains"]),
            new Seat(), new Seat(), new Seat()).Facade;
    }

    private static Task<PromptDto> Next(Channel<PromptDto> queue) =>
        queue.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static async Task<PromptDto> Answer(GameFacade game, Channel<PromptDto> queue, PromptDto prompt, GameCommand command)
    {
        await game.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        return await Next(queue);
    }
}
