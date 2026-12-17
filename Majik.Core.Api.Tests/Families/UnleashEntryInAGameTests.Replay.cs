
using System.Text.Json;
using System.Threading.Channels;
using Majik.Bot;
using Majik.Core.Api.BotReplay;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Decisions;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.Game;
using Majik.Core.Zones;
using Majik.TestSupport;
using Moq;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class UnleashEntryInAGameTests
{
    private const int ReplaySeed = 6453;

    [Fact]
    public async Task ARealCastCanBeSavedAtTheEntryChoiceAndForkedWithEitherAnswer()
    {
        const int seed = ReplaySeed;
        var table = Position();
        table.KeepOpeningHands = true;
        using var game = table.Facade;
        var card = (Permanent)table.In(table.Alice, ZoneType.Hand, Cackler);
        var entered = new List<(ObjectRef, int)>();
        game.EventBus.Subscribe<CardMovedEvent>(e =>
        {
            if (e.Card == card && e.ToZone == ZoneType.Battlefield) entered.Add((card.Ref, CountersOn(card)));
        });

        GameSnapshot? saved = null;
        PromptDto? before = null;
        table.Observe = prompt =>
        {
            if (!IsUnleash(prompt)) return;
            Assert.Null(saved);
            Assert.Equal(game.Alice.Id, prompt.PlayerId);
            Assert.Equal(ZoneType.Stack, card.Zone);
            Assert.Empty(entered);
            Assert.DoesNotContain(nameof(CancelCastCommand), prompt.ExpectedKinds);
            before = prompt;
            saved = game.SaveSnapshot();
        };
        await table.RunAsync(table.InMain(() => LiveTable.Cast(card)));

        Assert.Empty(table.Problems);
        Assert.NotNull(saved);
        var live = Assert.Single(entered);
        Assert.Equal(1, live.Item2);

        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(saved))!;
        foreach (var accept in new[] { true, false })
        {
            var prompts = Channel.CreateUnbounded<PromptDto>();
            using var restored = await GameFacade.FromSnapshot(snapshot, () => Position().Facade,
                f => f.SubscribePrompts(p => prompts.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
            var again = (Permanent)restored.Alice.Zones.Stack.GetCards().Single(c => c.Name == Cackler);
            Assert.Equal(card.InstanceId, again.InstanceId);

            PromptDto offer;
            do { offer = await Read(prompts.Reader); } while (!IsUnleash(offer));
            Assert.Equal(before!.PlayerId, offer.PlayerId);
            Assert.Equal(before.YesNoView, offer.YesNoView);
            await restored.SubmitAsync(new ChooseYesNoCommand(accept) { PlayerId = offer.PlayerId })
                .WaitAsync(HangGuard.Bound);
            Assert.Contains(nameof(PassPriorityCommand), (await Read(prompts.Reader)).ExpectedKinds);
            Assert.Equal(ZoneType.Battlefield, again.Zone);
            Assert.Equal(live.Item1, again.Ref);
            Assert.Equal(accept ? 1 : 0, CountersOn(again));
        }
        Assert.Equal(1, CountersOn(card));

        static LiveTable Position()
        {
            using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
            return LiveTable.Create(new Seat(Hand: [Cackler], Battlefield: ["Swamp"]), new Seat());
        }
    }

    [Fact]
    public async Task ADepartingControllerHasNoPendingChoiceAndItsCardNeverEnters()
    {
        var table = LiveTable.Create(new Seat(Hand: [Cackler], Battlefield: ["Swamp"]), new Seat(), new Seat());
        using var game = table.Facade;
        var card = (Permanent)table.In(table.Alice, ZoneType.Hand, Cackler);
        var entries = new List<CardMovedEvent>();
        game.EventBus.Subscribe<CardMovedEvent>(e =>
        {
            if (e.Card == card && e.ToZone == ZoneType.Battlefield) entries.Add(e);
        });
        Task? departure = null;
        table.CancelPrompt = prompt =>
        {
            if (!IsUnleash(prompt)) return false;
            Assert.Null(departure);
            departure = game.ConcedeAsync(table.Alice.Id);
            return true;
        };

        await table.RunAsync(table.InMain(() => LiveTable.Cast(card)));
        Assert.NotNull(departure);
        await departure.WaitAsync(HangGuard.Bound);
        Assert.Empty(table.Problems);
        Assert.Single(table.Prompts, IsUnleash);
        Assert.Empty(entries);
        Assert.True(table.Alice.HasLost);
    }

    [Fact]
    public async Task CancellationBeforeTheAnswerDoesNotCommitEntry()
    {
        using var game = new TestGame();
        var card = (Permanent)game.Place(game.Alice, Cackler, ZoneType.Graveyard);
        var asked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var answer = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var agent = new Mock<IPlayerAgent>(MockBehavior.Strict);
        agent.SetupGet(a => a.Kind).Returns(SeatKind.Bot);
        agent.Setup(a => a.ChooseYesNoAsync(It.IsAny<Majik.Core.Game.GameContext>(), It.IsAny<string>(),
                It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns((Majik.Core.Game.GameContext _, string _, string _, CancellationToken token) =>
            {
                asked.SetResult();
                return answer.Task.WaitAsync(token);
            });
        game.SetAgent(game.Alice, agent.Object);
        using var cancel = new CancellationTokenSource();

        var move = game.Services.Zones.MoveCardAsync(card, ZoneType.Graveyard, ZoneType.Battlefield,
            Context(game, cancel.Token), game.Alice).AsTask();
        Assert.Same(asked.Task, await Task.WhenAny(asked.Task, move).WaitAsync(HangGuard.Bound));
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => move.WaitAsync(HangGuard.Bound));

        Assert.Equal(ZoneType.Graveyard, card.Zone);
        Assert.Equal(0, CountersOn(card));
        Assert.DoesNotContain(card, game.Alice.Zones.Battlefield.GetCards());
    }

    [Fact]
    public async Task TheExistingBotYesNoStreamAcceptsOrReplaysADecline()
    {
        var recorded = new List<BotDecisionRecord>();
        var (original, firstCounters) = await Play(player => new RecordingPlayerAgent(
            BotSeat.Create(player, "Unleash proof", seed: ReplaySeed), r =>
            {
                recorded.Add(r);
                return Task.CompletedTask;
            }));

        var decision = Assert.Single(recorded);
        Assert.Equal(BotDecisionKind.Entry, decision.Kind);
        var payload = Assert.IsType<EntryPayload>(decision.Payload);
        Assert.Equal((int)DecisionReason.AsEnters, payload.Prompt[0].IntValue);
        Assert.True(Assert.Single(payload.Answer).BoolValue);
        Assert.Equal(1, firstCounters);

        var decline = decision with { Payload = payload with { Answer = BotDecisionCodec.EncodeEntryAnswer(false) } };
        var (replayed, secondCounters) = await Play(_ => new ScriptedPlayerAgent([decline]));
        Assert.Equal(original, replayed);
        Assert.Equal(0, secondCounters);

        static async Task<(ObjectRef, int)> Play(Func<Majik.Core.Players.Player, IPlayerAgent> agent)
        {
            using var ids = DeterministicIdScope.Push(new DeterministicIdSource(ReplaySeed));
            using var game = new TestGame(seed: ReplaySeed);
            game.SetAgent(game.Alice, agent(game.Alice));
            var card = (Permanent)game.Place(game.Alice, Cackler, ZoneType.Graveyard);
            await Enter(game, card, game.Alice);
            return (card.Ref, CountersOn(card));
        }
    }

    private static bool IsUnleash(PromptDto prompt) => prompt.YesNoView?.Question.StartsWith("Unleash:", StringComparison.Ordinal) == true;

    private static async Task<PromptDto> Read(ChannelReader<PromptDto> reader) =>
        await reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
}
