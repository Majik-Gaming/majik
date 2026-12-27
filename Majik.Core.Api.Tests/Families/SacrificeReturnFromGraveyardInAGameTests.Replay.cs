using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class SacrificeReturnFromGraveyardInAGameTests
{
    private const int Seed = 9404;
    private const string Piker = "Goblin Piker";

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task SavedQuestionForksAndReplaysTheSamePayment(int seats)
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var live = Position(seats);
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var watching = live.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        var question = await ToOffer(live, prompts);
        var before = Fingerprint(live);
        var liveMoves = RecordMoves(live);
        var save = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;

        var declinedPrompts = Channel.CreateUnbounded<PromptDto>();
        using var declined = await Restore(declinedPrompts);
        var decline = await Current(declinedPrompts);
        Assert.Equal(question.YesNoView, decline.YesNoView);
        await Finish(declined, declinedPrompts, decline, false);
        Assert.Equal(before, Fingerprint(live));

        var replayPrompts = Channel.CreateUnbounded<PromptDto>();
        using var replay = await Restore(replayPrompts);
        var replayQuestion = await Current(replayPrompts);
        Assert.Equal(question.YesNoView, replayQuestion.YesNoView);
        var replayMoves = RecordMoves(replay);
        await Finish(replay, replayPrompts, replayQuestion, true);
        Assert.Equal(before, Fingerprint(live));
        await Finish(live, prompts, question, true);

        Assert.Equal(Fingerprint(live), Fingerprint(replay));
        Assert.Equal(liveMoves, replayMoves);
        Assert.NotEqual(Fingerprint(live), Fingerprint(declined));

        Task<GameFacade> Restore(Channel<PromptDto> channel) =>
            GameFacade.FromSnapshot(save, () => Position(seats),
                g => g.SubscribePrompts(p => channel.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PayerDepartureAtTheOfferOrPickerEndsResolution(bool atPicker)
    {
        using var live = Position(4);
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var watching = live.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        var question = await ToOffer(live, prompts);
        var moves = RecordMoves(live);
        if (atPicker)
        {
            var pick = await Answer(live, prompts, question, new ChooseYesNoCommand(true));
            Assert.Equal(2, pick.Candidates!.Count);
            Assert.Equal(live.Alice.Id, pick.PlayerId);
        }
        await live.ConcedeAsync(live.Alice.Id).WaitAsync(HangGuard.Bound);
        Assert.True(live.Alice.HasLost);
        Assert.NotEqual(live.Alice.Id, (await Next(prompts)).PlayerId);
        Assert.True(live.LiveStack.IsEmpty);
        Assert.DoesNotContain(moves, move => move is { From: ZoneType.Graveyard, To: ZoneType.Battlefield }
            or { From: ZoneType.Battlefield, To: ZoneType.Graveyard });
    }

    private static GameFacade Position(int seats)
    {
        var alice = new Seat(Hand: [Promise], Battlefield: [Piker, Changeling, "Swamp", "Swamp", "Swamp", "Swamp", "Swamp"],
            Graveyard: [Piker]);
        return (seats == 2 ? LiveTable.Create(alice, new Seat())
            : LiveTable.Create(alice, new Seat(), new Seat(), new Seat())).Facade;
    }

    private static async Task<PromptDto> ToOffer(GameFacade live, Channel<PromptDto> prompts)
    {
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 2, rng: new GameRandom(Seed));
        var card = Assert.Single(live.Alice.Zones.Hand.CardsView, c => c.Name == Promise);
        var prompt = await Next(prompts);
        var cast = false;
        while (prompt.YesNoView?.SourceCardName != Promise)
        {
            Assert.True(live.CurrentTurn <= 1, "the first turn passed without the spell offering its sacrifice");
            var option = !cast ? prompt.LegalActions?.CastOptions?.FirstOrDefault(o => o.CardInstanceId == card.InstanceId) : null;
            cast |= option is not null;
            var command = option is not null ? new CastSpellCommand(option.CardInstanceId, [], null, null, option.Id)
                : prompt.ManaPayment is not null ? new ChooseManaCommand([])
                : SnapshotReplayTests.NextCommand(live, prompt);
            prompt = await Answer(live, prompts, prompt, command);
        }
        Assert.Equal(live.Alice.Id, prompt.PlayerId);
        Assert.Equal(ZoneType.Stack, card.Zone);
        return prompt;
    }

    private static async Task Finish(GameFacade live, Channel<PromptDto> prompts, PromptDto question, bool pay)
    {
        var fodder = Assert.Single(live.Alice.Zones.Battlefield.CardsView, c => c.Name == Piker);
        var twin = Assert.Single(live.Alice.Zones.Graveyard.CardsView, c => c.Name == Piker);
        var next = await Answer(live, prompts, question, new ChooseYesNoCommand(pay));
        if (pay)
        {
            Assert.Contains(next.Candidates!, c => c.InstanceId == fodder.InstanceId);
            next = await Answer(live, prompts, next, new ChoiceCommand(next.ChoiceView!.Kind, [fodder.InstanceId]));
        }
        Assert.Contains(nameof(PassPriorityCommand), next.ExpectedKinds);
        Assert.Equal(pay ? ZoneType.Graveyard : ZoneType.Battlefield, fodder.Zone);
        Assert.Equal(pay ? ZoneType.Battlefield : ZoneType.Graveyard, twin.Zone);
        Assert.True(live.LiveStack.IsEmpty);
    }

    private static string Fingerprint(GameFacade game) =>
        StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);

    private static List<(Guid Card, ZoneType From, ZoneType To)> RecordMoves(GameFacade game)
    {
        var moves = new List<(Guid, ZoneType, ZoneType)>();
        game.EventBus.Subscribe<CardMovedEvent>(move => moves.Add((move.Card.InstanceId, move.FromZone, move.ToZone)));
        return moves;
    }

    private static async Task<PromptDto> Current(Channel<PromptDto> channel)
    {
        var current = await Next(channel);
        while (channel.Reader.TryRead(out var next)) current = next;
        return current;
    }

    private static Task<PromptDto> Next(Channel<PromptDto> channel) =>
        channel.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static async Task<PromptDto> Answer(GameFacade game, Channel<PromptDto> channel, PromptDto prompt, GameCommand command)
    {
        await game.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        return await Next(channel);
    }
}
