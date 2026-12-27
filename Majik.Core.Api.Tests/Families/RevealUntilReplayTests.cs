using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class RevealUntilReplayTests
{
    private const int Seed = 8431;
    private const string Harvest = "Abundant Harvest";

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheChoiceCanBeReplayedAndForkedBeforeTheLibraryIsRevealed(int seats)
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var live = Position(seats).Facade;
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var watching = live.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        var offer = await ToKind(live, prompts);
        var before = Fingerprint(live);
        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;

        var replayPrompts = Channel.CreateUnbounded<PromptDto>();
        using var replay = await Restore(replayPrompts);
        var replayOffer = await FindChoice(replayPrompts);
        var forkPrompts = Channel.CreateUnbounded<PromptDto>();
        using var fork = await Restore(forkPrompts);
        var forkOffer = await FindChoice(forkPrompts);

        Assert.Equal(before, Fingerprint(replay));
        Assert.Equal(before, Fingerprint(fork));
        var nonland = await Finish(fork, forkPrompts, forkOffer, 1);
        Assert.Equal(before, Fingerprint(live));
        var land = await Finish(live, prompts, offer, 0);
        Assert.NotEqual(land.Revealed[^1], nonland.Revealed[^1]);
        var replayed = await Finish(replay, replayPrompts, replayOffer, 0);
        Assert.Equal(land.Revealed, replayed.Revealed);
        Assert.Equal(land.State, replayed.State);

        async Task<GameFacade> Restore(Channel<PromptDto> output)
        {
            using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
            return await GameFacade.FromSnapshot(snapshot, () => Position(seats).Facade,
                g => g.SubscribePrompts(p => output.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
        }
    }

    [Fact]
    public async Task DepartureAtTheKindChoiceDoesNotRevealAnything()
    {
        var table = Position(4);
        using var game = table.Facade;
        var reveals = new List<CardRevealedEvent>();
        game.EventBus.Subscribe<CardRevealedEvent>(reveals.Add);
        Task? concession = null;
        table.CancelPrompt = prompt =>
        {
            if (!IsChoice(prompt)) return false;
            concession = game.ConcedeAsync(game.Alice.Id);
            return true;
        };

        await table.RunAsync(table.InMain(() => LiveTable.Cast(table.In(table.Alice, ZoneType.Hand, Harvest))));

        Assert.NotNull(concession);
        await concession.WaitAsync(HangGuard.Bound);
        Assert.Empty(table.Problems);
        Assert.True(game.Alice.HasLost);
        Assert.Empty(reveals);
        Assert.True(game.LiveStack.IsEmpty);
    }

    private static LiveTable Position(int seats)
    {
        var caster = new Seat(Hand: [Harvest], Battlefield: ["Forest"], Library: ScenarioKit.Library, Wastes: 0);
        return seats == 2 ? LiveTable.Create(caster, new Seat())
            : LiveTable.Create(caster, new Seat(), new Seat(), new Seat());
    }

    private static async Task<PromptDto> ToKind(GameFacade game, Channel<PromptDto> prompts)
    {
        var card = game.Alice.Zones.Hand.CardsView.Single(c => c.Name == Harvest);
        await game.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(Seed));
        var next = await Next(prompts);
        for (var steps = 0; !IsChoice(next) && steps < 60; steps++)
        {
            var command = card.Zone == ZoneType.Hand && next.LegalActions?.CastableCardIds.Contains(card.InstanceId) == true
                ? LiveTable.Cast(card) : next.ExpectedKinds.Contains(nameof(ChooseManaCommand)) ? new ChooseManaCommand([])
                : SnapshotReplayTests.NextCommand(game, next);
            await Submit(game, next, command);
            next = await Next(prompts);
        }
        Assert.True(IsChoice(next));
        return next;
    }

    private static async Task<(Guid[] Revealed, string State)> Finish(
        GameFacade game, Channel<PromptDto> prompts, PromptDto offer, int mode)
    {
        var library = game.Alice.Zones.Library.CardsView.ToArray();
        Assert.All(library, card => Assert.False(HiddenZoneReveals.GrantsSight(card, game.Bob)));
        var expected = Array.FindIndex(library, card => CurrentCharacteristics.HasType(card, CardType.Land) == (mode == 0));
        Assert.InRange(expected, 0, library.Length - 1);
        var reveals = new List<Guid>();
        game.EventBus.Subscribe<CardRevealedEvent>(e => reveals.Add(e.Card.InstanceId));
        await Submit(game, offer, new ChooseModeCommand(mode));
        Assert.Contains(nameof(PassPriorityCommand), (await Next(prompts)).ExpectedKinds);

        Assert.Equal(library[..(expected + 1)].Select(c => c.InstanceId), reveals);
        Assert.Equal(ZoneType.Hand, library[expected].Zone);
        Assert.All(game.Alice.Zones.Library.CardsView, card => Assert.False(HiddenZoneReveals.GrantsSight(card, game.Bob)));
        return ([.. reveals], Fingerprint(game));
    }

    private static bool IsChoice(PromptDto prompt) =>
        prompt.ModeOptions?.Select(option => option.Text).SequenceEqual(["Land", "Nonland"]) == true;

    private static async Task<PromptDto> FindChoice(Channel<PromptDto> prompts)
    {
        var next = await Next(prompts);
        while (!IsChoice(next)) next = await Next(prompts);
        return next;
    }

    private static Task<PromptDto> Next(Channel<PromptDto> prompts) =>
        prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static Task Submit(GameFacade game, PromptDto prompt, GameCommand command) =>
        game.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);

    private static string Fingerprint(GameFacade game) =>
        StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);
}
