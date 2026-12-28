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

public sealed partial class LiveGraveyardBoundInAGameTests
{
    private const int Seed = 29715;

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task SavingTheOfferPreservesBothChoicesAndReplaysTheExactReturn(int seats)
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var live = Position(seats);
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var watching = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        var offer = await ReachOffer(live, prompts);
        var candidateIds = offer.Candidates!.Select(candidate => candidate.InstanceId).ToArray();
        Assert.Equal(2, candidateIds.Length);
        var before = Fingerprint(live);
        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;

        async Task<(string Fingerprint, List<Guid> Moves)> RestoreAndChoose(Guid target)
        {
            using var restoredIds = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
            var restoredPrompts = Channel.CreateUnbounded<PromptDto>();
            using var restored = await GameFacade.FromSnapshot(snapshot, () => Position(seats),
                game => game.SubscribePrompts(prompt => restoredPrompts.Writer.TryWrite(prompt))).WaitAsync(HangGuard.Bound);
            var resumed = await Current(restoredPrompts);
            Assert.Equal(candidateIds, resumed.Candidates!.Select(candidate => candidate.InstanceId));
            return await Complete(restored, restoredPrompts, resumed, target);
        }

        var alternative = await RestoreAndChoose(candidateIds[1]);
        var replay = await RestoreAndChoose(candidateIds[0]);
        Assert.Equal(before, Fingerprint(live));
        var original = await Complete(live, prompts, offer, candidateIds[0]);

        Assert.Equal(original.Fingerprint, replay.Fingerprint);
        Assert.Equal(original.Moves, replay.Moves);
        Assert.NotEqual(original.Fingerprint, alternative.Fingerprint);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ControllerConcessionCancelsTheOfferOrTheWaitingReturn(bool onStack)
    {
        using var live = Position(4);
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var watching = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        var offer = await ReachOffer(live, prompts);
        var moves = Returns(live);
        if (onStack)
        {
            await Send(live, prompts, offer, new ChooseTargetsCommand([offer.Candidates![0].InstanceId]));
            Assert.Single(live.LiveStack.OnStack());
        }
        await live.ConcedeAsync(live.Alice.Id).WaitAsync(HangGuard.Bound);

        Assert.True(live.Alice.HasLost);
        Assert.Empty(moves);
        Assert.True(live.LiveStack.IsEmpty);
    }

    private static GameFacade Position(int seats)
    {
        var alice = new Seat(Battlefield: [Julian], Graveyard: ["Savannah Lions", "Llanowar Elves", "Hill Giant"]);
        return (seats == 2 ? LiveTable.Create(alice, new Seat())
            : LiveTable.Create(alice, new Seat(), new Seat(), new Seat())).Facade;
    }

    private static async Task<PromptDto> ReachOffer(GameFacade game, Channel<PromptDto> prompts)
    {
        await game.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 2, rng: new GameRandom(Seed));
        var source = Assert.Single(game.Alice.Zones.Battlefield.CardsView, card => card.Name == Julian);
        var prompt = await Current(prompts);
        while (!prompt.ExpectedKinds.Contains(nameof(ChooseTargetsCommand)))
        {
            Assert.InRange(game.CurrentTurn, 0, 1);
            var command = prompt.ExpectedKinds.Contains(nameof(DeclareAttackersCommand))
                ? new DeclareAttackersCommand([new(source.InstanceId, game.Bob.Id)])
                : SnapshotReplayTests.NextCommand(game, prompt);
            prompt = await Send(game, prompts, prompt, command);
        }
        Assert.Equal(game.Alice.Id, prompt.PlayerId);
        return prompt;
    }

    private static async Task<(string Fingerprint, List<Guid> Moves)> Complete(GameFacade game, Channel<PromptDto> prompts,
        PromptDto offer, Guid target)
    {
        var moves = Returns(game);
        var prompt = await Send(game, prompts, offer, new ChooseTargetsCommand([target]));
        while (!game.LiveStack.IsEmpty) prompt = await Send(game, prompts, prompt, new PassPriorityCommand());

        Assert.Equal(target, Assert.Single(moves));
        Assert.Contains(game.Alice.Zones.Battlefield.CardsView, card => card.InstanceId == target);
        return (Fingerprint(game), moves);
    }

    private static List<Guid> Returns(GameFacade game)
    {
        var moves = new List<Guid>();
        game.EventBus.Subscribe<CardMovedEvent>(move =>
        {
            if (move is { FromZone: ZoneType.Graveyard, ToZone: ZoneType.Battlefield }) moves.Add(move.Card.InstanceId);
        });
        return moves;
    }

    private static string Fingerprint(GameFacade game) =>
        StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);

    private static async Task<PromptDto> Send(GameFacade game, Channel<PromptDto> prompts, PromptDto prompt, GameCommand command)
    {
        await game.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        return await Current(prompts);
    }

    private static async Task<PromptDto> Current(Channel<PromptDto> prompts)
    {
        var current = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
        while (prompts.Reader.TryRead(out var next)) current = next;
        return current;
    }
}
