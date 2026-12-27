using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

public sealed partial class OrdinarySplitSpellsInAGameTests
{
    [Fact]
    public async Task AReplayAtPaymentKeepsTheChosenFaceAndAForkMayCancelIt()
    {
        const int seed = 709;
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = Position();
        var originalFlow = Channel.CreateUnbounded<PromptDto>();
        using var listen = live.SubscribePrompts(prompt => originalFlow.Writer.TryWrite(prompt));
        var original = Split(live);
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 2, rng: new GameRandom(seed));

        var cast = false;
        var prompt = await Next(originalFlow);
        for (var i = 0; i < 40 && !IsPayment(prompt); i++)
        {
            var command = Offer(prompt, original, "split-right", ref cast)
                ?? (prompt.ExpectedKinds.Contains(nameof(ChooseTargetsCommand)) ? Target(live) : SnapshotReplayTests.NextCommand(live, prompt));
            await Submit(live, prompt, command);
            prompt = await Next(originalFlow);
        }
        Assert.True(cast && IsPayment(prompt));
        var pending = Fingerprint(live);
        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        var forkFlow = Channel.CreateUnbounded<PromptDto>();
        var replayFlow = Channel.CreateUnbounded<PromptDto>();
        using var fork = await Restore(forkFlow);
        using var replay = await Restore(replayFlow);
        var cancelled = await Latest(forkFlow);
        var restored = await Latest(replayFlow);
        Assert.Equal(prompt.PlayerId, restored.PlayerId);
        Assert.Equal(prompt.ExpectedKinds, restored.ExpectedKinds);
        Assert.Equal(pending, Fingerprint(replay));
        Assert.Equal(pending, Fingerprint(fork));

        await Submit(fork, cancelled, new CancelCastCommand());
        var next = await Next(forkFlow);
        Assert.Equal(ZoneType.Hand, Split(fork).Zone);
        Assert.Contains(next.LegalActions!.CastOptions!, option => option.CardInstanceId == original.InstanceId && option.Id == "split-left");
        Assert.Equal(pending, Fingerprint(live));

        var played = await Finish(live, originalFlow, prompt);
        Assert.Equal(played, await Finish(replay, replayFlow, restored));
        Assert.Equal(ZoneType.Hand, Split(fork).Zone);

        static GameFacade Position() =>
            Table(4, new Seat(Hand: [Collision], Battlefield: ["Mountain", "Forest", "Grizzly Bears"]),
                new Seat(Battlefield: ["Wind Drake"])).Facade;

        Task<GameFacade> Restore(Channel<PromptDto> flow) => GameFacade.FromSnapshot(snapshot, Position,
            onFacadeCreated: game => game.SubscribePrompts(message => flow.Writer.TryWrite(message))).WaitAsync(HangGuard.Bound);

        static Card Split(GameFacade game) => Assert.IsAssignableFrom<Card>(
            game.Alice.Zones.Hand.CardsView.Single(card => card.Name == Collision));
    }

    private static bool IsPayment(PromptDto prompt) => prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand));

    private static ChooseTargetsCommand Target(GameFacade game) => new(
        [game.Alice.Zones.Battlefield.CardsView.Single(card => card.Name == "Grizzly Bears").InstanceId]);

    private static string Fingerprint(GameFacade game) =>
        StateFingerprint.Of(game.Seats, game.LiveStack, game.Game.Services.Triggers.PendingCount, includeStackIdentity: true);

    private static Task<PromptDto> Next(Channel<PromptDto> flow) => flow.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static async Task<PromptDto> Latest(Channel<PromptDto> flow)
    {
        var pending = await Next(flow);
        while (flow.Reader.TryRead(out var later)) pending = later;
        return pending;
    }

    private static async Task Submit(GameFacade game, PromptDto prompt, GameCommand command) =>
        await game.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);

    private static async Task<(string State, string Events)> Finish(GameFacade game, Channel<PromptDto> flow, PromptDto prompt)
    {
        var events = new List<string>();
        game.EventBus.Subscribe<SpellCastEvent>(e => events.Add(e.Spell.Card.Name));
        game.EventBus.Subscribe<CardMovedEvent>(e =>
        {
            if (e.ToZone == ZoneType.Graveyard && e.Card.Name == Collision) events.Add(e.Card.Name);
        });
        await Submit(game, prompt, new ChooseManaCommand([]));
        for (var i = 0; i < 24; i++)
        {
            prompt = await Next(flow);
            if (game.Alice.Zones.Graveyard.CardsView.Any(card => card.Name == Collision))
            {
                Assert.Equal(new[] { "Colossus", Collision }, events);
                return (Fingerprint(game), string.Join("|", events));
            }
            await Submit(game, prompt, SnapshotReplayTests.NextCommand(game, prompt));
        }
        throw new InvalidOperationException("The paid half did not resolve.");
    }
}
