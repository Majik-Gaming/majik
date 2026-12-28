using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class CreatedTokenFateInAGameTests
{
    [Fact]
    public async Task SaveBetweenCreationAndTheDelayedFiringKeepsTheExactToken()
    {
        const int seed = 5112;
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = Position();
        var stream = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => stream.Writer.TryWrite(prompt));
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(seed));
        var attacker = Assert.Single(live.Alice.Zones.Battlefield.CardsView, permanent => permanent.Name == Geist);
        var prompt = await Next(stream);
        while (live.LiveStack.Top is not DelayedTriggeredAbility)
        {
            var command = prompt.PlayerId == live.Alice.Id && prompt.AttackOptions is { Count: > 0 }
                ? new DeclareAttackersCommand([new(attacker.InstanceId, live.Bob.Id)])
                : SnapshotReplayTests.NextCommand(live, prompt);
            prompt = await Answer(live, stream, prompt, command);
        }
        var token = Assert.Single(live.Alice.Zones.Battlefield.CardsView.OfType<Permanent>(), card => card.IsToken);
        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        var replayStream = Channel.CreateUnbounded<PromptDto>();
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var replay = await GameFacade.FromSnapshot(snapshot, Position,
            game => game.SubscribePrompts(value => replayStream.Writer.TryWrite(value))).WaitAsync(HangGuard.Bound);
        var restoredPrompt = await Next(replayStream);
        while (replayStream.Reader.TryRead(out var later)) restoredPrompt = later;
        var restoredToken = Assert.Single(replay.Alice.Zones.Battlefield.CardsView.OfType<Permanent>(), card => card.IsToken);
        Assert.Equal(token.Ref, restoredToken.Ref);
        Assert.Equal(Fingerprint(live), Fingerprint(replay));
        while (token.IsPresentOnBattlefield)
            prompt = await Answer(live, stream, prompt, SnapshotReplayTests.NextCommand(live, prompt));
        while (restoredToken.IsPresentOnBattlefield)
            restoredPrompt = await Answer(replay, replayStream, restoredPrompt, SnapshotReplayTests.NextCommand(replay, restoredPrompt));
        Assert.Equal(Fingerprint(live), Fingerprint(replay));

        static GameFacade Position() => LiveTable.Create(new Seat(Battlefield: [Geist]), new Seat()).Facade;
        static string Fingerprint(GameFacade game) =>
            StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);
        static Task<PromptDto> Next(Channel<PromptDto> prompts) => prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

        static async Task<PromptDto> Answer(GameFacade game, Channel<PromptDto> prompts, PromptDto current, GameCommand command)
        {
            await game.SubmitAsync(command with { PlayerId = current.PlayerId }).WaitAsync(HangGuard.Bound);
            return await Next(prompts);
        }
    }
}
