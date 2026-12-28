using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class RevealTopCastInAGameTests
{
    private const int Seed = 23744;

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task SavingAnOpenPublicOfferReplaysItAndAllowsIndependentAnswers(int seats)
    {
        using var live = SpockPosition(seats);
        var livePrompts = Channel.CreateUnbounded<PromptDto>();
        using var watching = live.SubscribePrompts(prompt => livePrompts.Writer.TryWrite(prompt));
        var liveReveals = new List<CardRevealedEvent>();
        live.EventBus.Subscribe<CardRevealedEvent>(liveReveals.Add);
        var liveOffer = await ReachSpockOffer(live, livePrompts);
        var original = PublicOffer(live, liveOffer);
        var save = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;

        var forkPrompts = Channel.CreateUnbounded<PromptDto>();
        using var fork = await GameFacade.FromSnapshot(save, () => SpockPosition(seats),
            facade => facade.SubscribePrompts(prompt => forkPrompts.Writer.TryWrite(prompt))).WaitAsync(HangGuard.Bound);
        var forkOffer = await NextSpockPrompt(forkPrompts);
        var forkCard = PublicOffer(fork, forkOffer);
        Assert.Equal(original.Ref, forkCard.Ref);
        Assert.Equal(liveOffer.RevealView!.Label, forkOffer.RevealView!.Label);
        Assert.Equal(Fingerprint(live), Fingerprint(fork));

        var replayPrompts = Channel.CreateUnbounded<PromptDto>();
        var replayReveals = new List<CardRevealedEvent>();
        using var replay = await GameFacade.FromSnapshot(save, () => SpockPosition(seats), facade =>
        {
            facade.EventBus.Subscribe<CardRevealedEvent>(replayReveals.Add);
            facade.SubscribePrompts(prompt => replayPrompts.Writer.TryWrite(prompt));
        }).WaitAsync(HangGuard.Bound);
        var replayOffer = await NextSpockPrompt(replayPrompts);
        Assert.Equal(original.Ref, PublicOffer(replay, replayOffer).Ref);
        Assert.Equal(liveReveals.Select(RevealIdentity), replayReveals.Select(RevealIdentity));
        Assert.Single(replayReveals);

        await SendSpockAnswer(fork, forkPrompts, forkOffer, new ChooseFromRevealedCommand(null));
        Assert.Equal(ZoneType.Hand, forkCard.Zone);
        Assert.Equal(ZoneType.Library, original.Zone);
        await SendSpockAnswer(live, livePrompts, liveOffer, new ChooseFromRevealedCommand(original.InstanceId));
        await SendSpockAnswer(replay, replayPrompts, replayOffer, new ChooseFromRevealedCommand(original.InstanceId));
        Assert.Equal(ZoneType.Stack, original.Zone);
        Assert.Equal(Fingerprint(live), Fingerprint(replay));
    }

    [Fact]
    public async Task LeavingDuringTheOfferCannotCastOrDraw()
    {
        using var live = SpockPosition(4);
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var watching = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        var offer = await ReachSpockOffer(live, prompts);
        var card = PublicOffer(live, offer);
        var draws = new List<CardDrawnEvent>();
        live.EventBus.Subscribe<CardDrawnEvent>(draws.Add);

        await live.ConcedeAsync(live.Alice.Id).WaitAsync(HangGuard.Bound);
        var next = await NextSpockPrompt(prompts);

        Assert.True(live.Alice.HasLost);
        Assert.True(card.HasLeftTheGame);
        Assert.NotEqual(live.Alice.Id, next.PlayerId);
        Assert.Empty(draws);
    }

    private static GameFacade SpockPosition(int seats)
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        var repository = EmbeddedCardRepository.Shared;
        ICard Shell(string name) => DeckCardShellBuilder.Build(repository.GetByName(name)!);
        var deck = Enumerable.Repeat("Grizzly Bears", 16);
        var facade = GameFacade.Create(new GameSetup(Enumerable.Range(0, seats).Select(seat =>
            new SeatSetup($"Seat {seat + 1}", (seat == 0 ? deck.Append(Spock) : deck).Select(Shell).ToArray())).ToArray(),
            repository, new GameOptions { UnprovedCardsArePlayable = true }));
        facade.Place(facade.Alice, facade.Alice.Zones.Library.CardsView.Single(card => card.Name == Spock), ZoneType.Hand);
        foreach (var name in new[] { "Forest", "Forest", "Plains", "Island", "Island" })
            facade.Place(facade.Alice, Shell(name), ZoneType.Battlefield);
        return facade;
    }

    private static async Task<PromptDto> ReachSpockOffer(GameFacade game, Channel<PromptDto> prompts)
    {
        var source = game.Alice.Zones.Hand.CardsView.Single(card => card.Name == Spock);
        await game.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 2, rng: new GameRandom(Seed));
        var prompt = await NextSpockPrompt(prompts);
        for (var attempt = 0; attempt < 64; attempt++)
        {
            if (prompt.RevealView is not null) return prompt;
            var cast = game.CurrentPhase == StepStateType.PreCombatMain && prompt.PlayerId == game.Alice.Id
                && source.Zone == ZoneType.Hand && prompt.ExpectedKinds.Contains(nameof(CastSpellCommand));
            var command = cast ? LiveTable.Cast(source)
                : prompt.ManaPayment?.PayableSources is { } mana ? new ChooseManaCommand(mana.Select(s => s.PermanentId).ToArray())
                : SnapshotReplayTests.NextCommand(game, prompt);
            prompt = await SendSpockAnswer(game, prompts, prompt, command);
        }
        throw new InvalidOperationException("No public offer arrived.");
    }

    private static Card PublicOffer(GameFacade game, PromptDto offer)
    {
        Assert.Equal(game.Alice.Id, offer.PlayerId);
        Assert.Contains(nameof(ChooseFromRevealedCommand), offer.ExpectedKinds);
        var reveal = Assert.IsType<RevealView>(offer.RevealView);
        var card = Assert.IsAssignableFrom<Card>(game.Alice.Zones.Library.CardsView[0]);
        Assert.Equal(card.InstanceId, Assert.Single(reveal.Revealed).InstanceId);
        Assert.Equal(card.InstanceId, Assert.Single(reveal.EligibleInstanceIds));
        Assert.True(reveal.Optional);
        Assert.All(game.Seats, viewer => Assert.True(SeatCardView.Of(viewer, card).MayKnowFace));
        return card;
    }

    private static (Guid Card, Guid Player, ZoneType From, string Reason) RevealIdentity(CardRevealedEvent reveal) =>
        (reveal.Card.InstanceId, reveal.Player.Id, reveal.From, reveal.Reason);

    private static string Fingerprint(GameFacade game) =>
        StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);

    private static async Task<PromptDto> SendSpockAnswer(GameFacade game, Channel<PromptDto> prompts, PromptDto prompt,
        GameCommand command)
    {
        await game.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        return await NextSpockPrompt(prompts);
    }

    private static async Task<PromptDto> NextSpockPrompt(Channel<PromptDto> prompts)
    {
        var current = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
        while (prompts.Reader.TryRead(out var later)) current = later;
        return current;
    }
}
