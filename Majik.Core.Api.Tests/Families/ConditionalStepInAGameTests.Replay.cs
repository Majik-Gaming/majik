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

public sealed partial class ConditionalStepInAGameTests
{
    private const int ReplaySeed = 352462426;
    private const string Imp = "Stinkweed Imp";
    private const string Dredge = "Dredge 5? (mill 5 and return Stinkweed Imp from graveyard to hand)";

    [Fact]
    public async Task ThePendingDrawCanReplayAndTakeADifferentReplacementAnswer()
    {
        using var live = ReplayPosition();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var watch = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 3, rng: new GameRandom(ReplaySeed));
        var prompt = await Next(prompts);
        for (var remaining = 300; prompt.YesNoView?.Question != Dredge || live.CurrentPhase != StepStateType.End; remaining--)
        {
            Assert.True(remaining > 0, "The opponent's end-step draw should reach its dredge prompt.");
            prompt = await Answer(live, prompts, prompt, prompt.YesNoView?.Question == Dredge
                ? new ChooseYesNoCommand(false) : SnapshotReplayTests.NextCommand(live, prompt));
        }

        Assert.Equal(live.Bob.Id, prompt.PlayerId);
        var life = live.Bob.LifeTotal;
        var pending = Fingerprint(live);
        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        var replayPrompts = Channel.CreateUnbounded<PromptDto>();
        var alternatePrompts = Channel.CreateUnbounded<PromptDto>();
        using var replay = await Restore(replayPrompts);
        using var alternate = await Restore(alternatePrompts);
        var replayChoice = await Next(replayPrompts);
        var alternateChoice = await Next(alternatePrompts);
        Assert.Equal(prompt.YesNoView, replayChoice.YesNoView);
        Assert.Equal(pending, Fingerprint(replay));

        var draws = RecordDraws(live);
        var replayDraws = RecordDraws(replay);
        await Answer(alternate, alternatePrompts, alternateChoice, new ChooseYesNoCommand(true));
        Assert.Contains(alternate.Bob.Zones.Hand.CardsView, card => card.Name == Imp);
        Assert.Equal(life - 2, alternate.Bob.LifeTotal);
        Assert.Equal(pending, Fingerprint(live));

        await Answer(live, prompts, prompt, new ChooseYesNoCommand(false));
        await Answer(replay, replayPrompts, replayChoice, new ChooseYesNoCommand(false));
        Assert.Equal(life - 2, live.Bob.LifeTotal);
        Assert.Single(draws);
        Assert.Equal(draws, replayDraws);
        Assert.Equal(Fingerprint(live), Fingerprint(replay));

        Task<GameFacade> Restore(Channel<PromptDto> channel) => GameFacade.FromSnapshot(snapshot, ReplayPosition,
            facade => facade.SubscribePrompts(next => channel.Writer.TryWrite(next))).WaitAsync(HangGuard.Bound);
    }

    private static GameFacade ReplayPosition()
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(ReplaySeed));
        return LiveTable.CreateWithRepository(EmbeddedCardRepository.Shared,
            new Seat(Battlefield: [Visions]),
            new Seat(Hand: ["Island", "Island", "Island"], Graveyard: [Imp]),
            new Seat(), new Seat()).Facade;
    }

    private static string Fingerprint(GameFacade game) =>
        StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);

    private static List<(Guid Player, Guid Card)> RecordDraws(GameFacade game)
    {
        var draws = new List<(Guid, Guid)>();
        game.EventBus.Subscribe<CardDrawnEvent>(draw => draws.Add((draw.Player.Id, draw.Card.InstanceId)));
        return draws;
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
}
