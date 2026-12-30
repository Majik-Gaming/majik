using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

public sealed class CastSelfSacrificeReplayTests
{
    private const int Seed = 52197;
    private const string Land = "Sanctum of Ugin";
    private const string Spell = "Eldrazi Devastator";
    private const string Match = "Wurmcoil Engine";

    private static GameFacade Position() => LiveTable.Create(
        new Seat(Hand: [Spell], Battlefield: [Land, .. Enumerable.Repeat("Wastes", 8)], Wastes: 16,
            Library: [Match, Match, Match, "Hill Giant", "Hill Giant", "Sol Ring"]),
        new Seat(Wastes: 12), new Seat(Wastes: 12), new Seat(Wastes: 12)).Facade;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReplayKeepsThePaymentOrSearchPending_AndTheGamesCanChooseIndependently(bool atSearch)
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var live = Position();
        var livePrompts = Channel.CreateUnbounded<PromptDto>();
        using var watching = live.SubscribePrompts(prompt => livePrompts.Writer.TryWrite(prompt));
        var offer = await ToOffer(live, livePrompts);
        var before = atSearch ? await Answer(live, livePrompts, offer, new ChooseYesNoCommand(true)) : offer;
        var save = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        var fingerprint = Fingerprint(live);

        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        var replayPrompts = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(save, Position,
            game => game.SubscribePrompts(prompt => replayPrompts.Writer.TryWrite(prompt))).WaitAsync(HangGuard.Bound);
        var restored = await Next(replayPrompts);
        while (replayPrompts.Reader.TryRead(out var later)) restored = later;
        Assert.Equal(before.PlayerId, restored.PlayerId);
        Assert.Equal(before.ExpectedKinds, restored.ExpectedKinds);
        Assert.Equal(before.YesNoView, restored.YesNoView);
        Assert.Equal((before.Candidates ?? []).Select(c => c.InstanceId), (restored.Candidates ?? []).Select(c => c.InstanceId));
        Assert.Equal(fingerprint, Fingerprint(replay));
        var replayHand = replay.Alice.Zones.Hand.CardsView.Select(card => card.InstanceId).ToArray();
        if (atSearch)
            await Answer(replay, replayPrompts, restored, new ChooseLibraryPickCommand(null));
        else
            await Answer(replay, replayPrompts, restored, new ChooseYesNoCommand(false));
        Assert.Equal(replayHand, replay.Alice.Zones.Hand.CardsView.Select(card => card.InstanceId));
        Assert.Equal(!atSearch, replay.Alice.Zones.Battlefield.CardsView.Any(card => card.Name == Land));
        Assert.Equal(fingerprint, Fingerprint(live));

        var search = atSearch ? before : await Answer(live, livePrompts, before, new ChooseYesNoCommand(true));
        Assert.Equal(live.Alice.Id, search.SearchedLibraryOf);
        Assert.Contains(search.LibraryView!, card => card.Name == "Hill Giant");
        Assert.All(search.Candidates!, card => Assert.Equal(Match, card.Name));
        var wanted = search.Candidates!.First();
        var events = new List<string>();
        live.EventBus.Subscribe<CardRevealedEvent>(e =>
        {
            if (e.Card.InstanceId == wanted.InstanceId && e.Viewers is null) events.Add("reveal");
        });
        live.EventBus.Subscribe<CardMovedEvent>(e =>
        {
            if (e.ArrivedCard.InstanceId == wanted.InstanceId && e.ToZone == ZoneType.Hand) events.Add("hand");
        });
        live.EventBus.Subscribe<LibraryShuffledEvent>(e =>
        {
            if (e.Player == live.Alice) events.Add("shuffle");
        });
        await Answer(live, livePrompts, search, new ChooseLibraryPickCommand(wanted.InstanceId));
        Assert.Equal(new[] { "reveal", "hand", "shuffle" }, events);
        Assert.Contains(live.Alice.Zones.Hand.CardsView, card => card.InstanceId == wanted.InstanceId);
        Assert.Contains(live.Alice.Zones.Graveyard.CardsView, card => card.Name == Land);
        Assert.False(live.LiveStack.IsEmpty, "the cast spell still waits");
    }

    // CR 800.4a: the player can leave the game while their payment is waiting.
    [Fact]
    public async Task ConcedingAtTheOfferCancelsThePaymentAndSearch()
    {
        using var game = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var watching = game.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        var offer = await ToOffer(game, prompts);
        var sacrifices = 0;
        game.EventBus.Subscribe<PermanentSacrificedEvent>(e =>
        {
            if (e.SacrificedCard.Name == Land) sacrifices++;
        });
        await game.ConcedeAsync(offer.PlayerId).WaitAsync(HangGuard.Bound);
        var next = await Next(prompts);
        Assert.True(game.Alice.HasLost);
        Assert.NotEqual(offer.PlayerId, next.PlayerId);
        Assert.Null(next.SearchedLibraryOf);
        Assert.Equal(0, sacrifices);
    }

    private static async Task<PromptDto> ToOffer(GameFacade game, Channel<PromptDto> prompts)
    {
        var spell = Assert.Single(game.Alice.Zones.Hand.CardsView, card => card.Name == Spell);
        await game.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 3, rng: new GameRandom(Seed));
        var prompt = await Next(prompts);
        var cast = false;
        while (prompt.YesNoView?.SourceCardName != Land)
        {
            Assert.False(game.ActivePlayerId == game.Bob.Id, "the payment is offered on Alice's turn");
            GameCommand command;
            if (!cast && prompt.LegalActions?.CastableCardIds.Contains(spell.InstanceId) == true)
            {
                command = LiveTable.Cast(spell);
                cast = true;
            }
            else if (prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand))) command = new ChooseManaCommand([]);
            else command = SnapshotReplayTests.NextCommand(game, prompt);
            prompt = await Answer(game, prompts, prompt, command);
        }
        Assert.True(cast);
        Assert.Equal(game.Alice.Id, prompt.PlayerId);
        Assert.Contains("sacrifice this land", prompt.YesNoView.Question, StringComparison.OrdinalIgnoreCase);
        return prompt;
    }

    private static string Fingerprint(GameFacade game) =>
        StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);

    private static Task<PromptDto> Next(Channel<PromptDto> prompts) =>
        prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static async Task<PromptDto> Answer(
        GameFacade game, Channel<PromptDto> prompts, PromptDto prompt, GameCommand command)
    {
        await game.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        return await Next(prompts);
    }
}
