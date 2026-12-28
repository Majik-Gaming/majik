using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class WholeHandRedrawReplayTests
{
    private const int Seed = 7360;
    private const string Ship = "U.S.S. Enterprise-C, Time-Tossed";

    [Fact]
    public async Task ACheckpointAtTheWholeHandQuestionCanReplayOrDecline()
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var live = Position();
        using var stop = new CancellationTokenSource(HangGuard.Bound);
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        var trace = Trace(live);
        var choice = await Start(live, prompts.Reader, stop.Token);
        Assert.Empty(trace);
        Assert.Contains("entire hand", choice.YesNoView!.Question);
        var originalState = Fingerprint(live);
        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;

        await Answer(live, prompts.Reader, choice, true, stop.Token);
        var result = Fingerprint(live);

        foreach (var accept in new[] { true, false })
        {
            using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
            var replayPrompts = Channel.CreateUnbounded<PromptDto>();
            List<string> replayTrace = [];
            using var replay = await GameFacade.FromSnapshot(saved, Position, facade =>
            {
                replayTrace = Trace(facade);
                facade.SubscribePrompts(prompt => replayPrompts.Writer.TryWrite(prompt));
            }, stop.Token).WaitAsync(stop.Token);
            var pending = await replayPrompts.Reader.ReadAsync(stop.Token);
            while (replayPrompts.Reader.TryRead(out var later)) pending = later;
            Assert.Equal(choice.YesNoView, pending.YesNoView);
            Assert.Equal(originalState, Fingerprint(replay));
            Assert.Empty(replayTrace);
            await Answer(replay, replayPrompts.Reader, pending, accept, stop.Token);
            if (accept)
            {
                Assert.Equal(result, Fingerprint(replay));
                Assert.Equal(trace, replayTrace);
            }
            else
            {
                Assert.NotEqual(result, Fingerprint(replay));
                Assert.Empty(replayTrace);
            }
        }
    }

    [Fact]
    public async Task DepartingAtTheWholeHandQuestionEndsTheRedraw()
    {
        using var live = Position();
        using var stop = new CancellationTokenSource(HangGuard.Bound);
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        var trace = Trace(live);
        var pending = await Start(live, prompts.Reader, stop.Token);
        Assert.Equal(live.Alice.Id, pending.PlayerId);

        await live.ConcedeAsync(live.Alice.Id).WaitAsync(stop.Token);

        var next = await prompts.Reader.ReadAsync(stop.Token);
        Assert.NotEqual(live.Alice.Id, next.PlayerId);
        Assert.True(live.Alice.HasLost);
        Assert.Empty(trace);
    }

    private static GameFacade Position()
    {
        var table = LiveTable.Create(new Seat(Hand: [Ship, "Lightning Bolt"],
            Battlefield: ["Wastes", "Wastes", "Wastes", "Wastes", "Wastes"]), new Seat(), new Seat(), new Seat());
        table.KeepOpeningHands = true;
        return table.Facade;
    }

    private static async Task<PromptDto> Start(GameFacade game, ChannelReader<PromptDto> prompts, CancellationToken ct)
    {
        var card = Assert.Single(game.Alice.Zones.Hand.CardsView, card => card.Name == Ship);
        await game.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(Seed), ct: ct);
        while (true)
        {
            var prompt = await prompts.ReadAsync(ct);
            if (prompt.YesNoView?.SourceCardName == Ship) return prompt;
            GameCommand command = prompt.LegalActions?.CastableCardIds.Contains(card.InstanceId) == true
                ? LiveTable.Cast(card) : prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand))
                    ? new ChooseManaCommand([]) : SnapshotReplayTests.NextCommand(game, prompt);
            await game.SubmitAsync(command with { PlayerId = prompt.PlayerId }, ct).WaitAsync(ct);
        }
    }

    private static async Task Answer(GameFacade game, ChannelReader<PromptDto> prompts, PromptDto prompt, bool yes, CancellationToken ct)
    {
        await game.SubmitAsync(new ChooseYesNoCommand(yes) { PlayerId = prompt.PlayerId }, ct).WaitAsync(ct);
        var next = await prompts.ReadAsync(ct);
        Assert.Contains(nameof(PassPriorityCommand), next.ExpectedKinds);
    }

    private static string Fingerprint(GameFacade game) =>
        StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);

    private static List<string> Trace(GameFacade game)
    {
        var trace = new List<string>();
        game.EventBus.Subscribe<DiscardedEvent>(e => trace.Add($"discard {e.Card.InstanceId}"));
        game.EventBus.Subscribe<CardDrawnEvent>(e =>
        {
            if (game.LiveStack.CurrentlyResolving is not null) trace.Add($"draw {e.Card.InstanceId}");
        });
        return trace;
    }
}
