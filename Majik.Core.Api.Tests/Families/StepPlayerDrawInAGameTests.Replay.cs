using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.StateMachine;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class StepPlayerDrawInAGameTests
{
    private const int ReplaySeed = 352462426;
    private const string Imp = "Stinkweed Imp";
    private const string DredgeQuestion = "Dredge 5? (mill 5 and return " + Imp + " from graveyard to hand)";

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheDrawersReplacementChoiceCanBeReplayedAndAnsweredIndependently(int seats)
    {
        using var live = ReplayPosition(seats);
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var watching = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        var prompt = await OpenMineDraw(live, prompts);

        var pending = Fingerprint(live);
        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        var replayPrompts = Channel.CreateUnbounded<PromptDto>();
        var forkPrompts = Channel.CreateUnbounded<PromptDto>();
        using var replay = await Restore(replayPrompts);
        using var fork = await Restore(forkPrompts);
        var replayChoice = await Next(replayPrompts);
        var forkChoice = await Next(forkPrompts);
        Assert.Equal(prompt.YesNoView, replayChoice.YesNoView);
        Assert.Equal(pending, Fingerprint(replay));
        Assert.Equal(pending, Fingerprint(fork));

        var liveDrawn = Drawn(live);
        var replayDrawn = Drawn(replay);
        await Answer(fork, forkPrompts, forkChoice, new ChooseYesNoCommand(true));
        Assert.Equal(1, fork.Bob.CardsDrawnThisTurn);
        Assert.Contains(fork.Bob.Zones.Hand.CardsView, card => card.Name == Imp);
        Assert.Equal(pending, Fingerprint(live));

        await Answer(live, prompts, prompt, new ChooseYesNoCommand(false));
        await Answer(replay, replayPrompts, replayChoice, new ChooseYesNoCommand(false));
        Assert.Equal(2, live.Bob.CardsDrawnThisTurn);
        Assert.Equal(live.Bob.Id, Assert.Single(liveDrawn).Player);
        Assert.Equal(liveDrawn, replayDrawn);
        Assert.Equal(Fingerprint(live), Fingerprint(replay));

        Task<GameFacade> Restore(Channel<PromptDto> channel) => GameFacade.FromSnapshot(snapshot, () => ReplayPosition(seats),
            facade => facade.SubscribePrompts(next => channel.Writer.TryWrite(next))).WaitAsync(HangGuard.Bound);
    }

    [Fact]
    public async Task ConcedingDuringTheMinesDrawDiscardsTheDrawersChoice()
    {
        using var game = ReplayPosition(4);
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var watching = game.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        await OpenMineDraw(game, prompts);
        var drawn = Drawn(game);

        await game.ConcedeAsync(game.Bob.Id).WaitAsync(HangGuard.Bound);

        Assert.True(game.Bob.HasLost);
        Assert.DoesNotContain(drawn, draw => draw.Player == game.Bob.Id);
        var next = await Next(prompts);
        Assert.NotEqual(game.Bob.Id, next.PlayerId);
        Assert.NotEqual(DredgeQuestion, next.YesNoView?.Question);
    }

    private static GameFacade ReplayPosition(int seats)
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(ReplaySeed));
        var positions = Enumerable.Repeat(new Seat(), seats).ToArray();
        positions[0] = new Seat(Battlefield: [Mine]);
        positions[1] = new Seat(Graveyard: [Imp]);
        return LiveTable.CreateWithRepository(EmbeddedCardRepository.Shared, positions).Facade;
    }

    private static async Task<PromptDto> OpenMineDraw(GameFacade game, Channel<PromptDto> prompts)
    {
        await game.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 2, rng: new GameRandom(ReplaySeed));
        var turnDraw = await UntilDredge(await Next(prompts), limit: 160);
        Assert.Equal(game.Bob.Id, turnDraw.PlayerId);
        Assert.Equal(0, game.Bob.CardsDrawnThisTurn);
        var additionalDraw = await UntilDredge(await Answer(game, prompts, turnDraw, new ChooseYesNoCommand(false)), limit: 30);
        Assert.Equal(StepStateType.Draw, game.CurrentPhase);
        Assert.Equal(game.Bob.Id, additionalDraw.PlayerId);
        Assert.Equal(1, game.Bob.CardsDrawnThisTurn);
        return additionalDraw;

        async Task<PromptDto> UntilDredge(PromptDto prompt, int limit)
        {
            for (var n = 0; prompt.YesNoView?.Question != DredgeQuestion; n++)
            {
                Assert.True(n < limit, "the draw should offer dredge");
                prompt = await Answer(game, prompts, prompt, SnapshotReplayTests.NextCommand(game, prompt));
            }
            return prompt;
        }
    }

    private static async Task<PromptDto> Next(Channel<PromptDto> prompts)
    {
        var prompt = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
        while (prompts.Reader.TryRead(out var later)) prompt = later;
        return prompt;
    }

    private static async Task<PromptDto> Answer(GameFacade game, Channel<PromptDto> prompts, PromptDto prompt,
        GameCommand command)
    {
        await game.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        return await Next(prompts);
    }

    private static string Fingerprint(GameFacade game) =>
        StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);

    private static List<(Guid Player, Guid Card, int Ordinal)> Drawn(GameFacade game)
    {
        var drawn = new List<(Guid, Guid, int)>();
        game.EventBus.Subscribe<CardDrawnEvent>(e => drawn.Add((e.Player.Id, e.Card.InstanceId, e.Ordinal)));
        return drawn;
    }
}
