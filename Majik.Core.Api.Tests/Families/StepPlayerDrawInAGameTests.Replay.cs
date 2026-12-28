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
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheDrawersReplacementChoiceCanBeReplayedAndAnsweredIndependently(int seats)
    {
        const int seed = 352462426;
        const string imp = "Stinkweed Imp";
        GameFacade Position()
        {
            using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
            var positions = Enumerable.Repeat(new Seat(), seats).ToArray();
            positions[0] = new Seat(Battlefield: [Mine]);
            positions[1] = new Seat(Graveyard: [imp]);
            return LiveTable.CreateWithRepository(EmbeddedCardRepository.Shared, positions).Facade;
        }

        using var live = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var watching = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 2, rng: new GameRandom(seed));
        var prompt = await Next(prompts);
        var dredge = $"Dredge 5? (mill 5 and return {imp} from graveyard to hand)";
        for (var n = 0; prompt.YesNoView?.Question != dredge; n++)
        {
            Assert.True(n < 160, "Bob's draw step should offer dredge");
            prompt = await Answer(live, prompts, prompt, SnapshotReplayTests.NextCommand(live, prompt));
        }
        Assert.Equal(live.Bob.Id, prompt.PlayerId);
        Assert.Equal(0, live.Bob.CardsDrawnThisTurn);
        prompt = await Answer(live, prompts, prompt, new ChooseYesNoCommand(false));
        for (var n = 0; prompt.YesNoView?.Question != dredge; n++)
        {
            Assert.True(n < 30, "the Mine draw should offer its own dredge");
            prompt = await Answer(live, prompts, prompt, SnapshotReplayTests.NextCommand(live, prompt));
        }
        Assert.Equal(StepStateType.Draw, live.CurrentPhase);
        Assert.Equal(live.Bob.Id, prompt.PlayerId);
        Assert.Equal(1, live.Bob.CardsDrawnThisTurn);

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
        Assert.Contains(fork.Bob.Zones.Hand.CardsView, card => card.Name == imp);
        Assert.Equal(pending, Fingerprint(live));

        await Answer(live, prompts, prompt, new ChooseYesNoCommand(false));
        await Answer(replay, replayPrompts, replayChoice, new ChooseYesNoCommand(false));
        Assert.Equal(2, live.Bob.CardsDrawnThisTurn);
        Assert.Equal(live.Bob.Id, Assert.Single(liveDrawn).Player);
        Assert.Equal(liveDrawn, replayDrawn);
        Assert.Equal(Fingerprint(live), Fingerprint(replay));

        Task<GameFacade> Restore(Channel<PromptDto> channel) => GameFacade.FromSnapshot(snapshot, Position,
            facade => facade.SubscribePrompts(next => channel.Writer.TryWrite(next))).WaitAsync(HangGuard.Bound);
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
