using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class CrypticCommandReplayTests
{
    private const int Seed = 42;
    private const string Spell = "Cryptic Command";
    private const string Bounce = "Sol Ring";
    private const string Creature = "Grizzly Bears";

    [Fact]
    public async Task SavedAtModeTargetAndPriorityPromptsReplaysTheSameGroup()
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var game = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = game.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        await game.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(Seed));
        var snapshots = new Dictionary<string, GameSnapshot>();
        var expected = await Finish(game, prompts, await Next(prompts), point =>
        {
            if (!snapshots.ContainsKey(point))
                snapshots.Add(point, JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(game.SaveSnapshot()))!);
        });

        Assert.Equal(new[] { "modes", "target", "stack" }, snapshots.Keys);
        foreach (var (point, snapshot) in snapshots)
        {
            using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
            var replayPrompts = Channel.CreateUnbounded<PromptDto>();
            using var replay = await GameFacade.FromSnapshot(snapshot, Position,
                facade => facade.SubscribePrompts(prompt => replayPrompts.Writer.TryWrite(prompt))).WaitAsync(HangGuard.Bound);
            var prompt = await Next(replayPrompts);
            while (replayPrompts.Reader.TryRead(out var later)) prompt = later;
            var actual = await Finish(replay, replayPrompts, prompt, _ => { });
            Assert.True(actual.Fingerprint == expected.Fingerprint, point);
            Assert.Equal(expected.Taps, actual.Taps);
        }
    }

    [Fact]
    public async Task AConcedingCasterDoesNotFinishAnnouncingTheModes()
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var game = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = game.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        await game.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(Seed));
        var prompt = await Next(prompts);
        while (prompt.ModeOptions is not { Count: > 0 })
        {
            var command = CastFromHand(game, prompt) ?? SnapshotReplayTests.NextCommand(game, prompt);
            await game.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
            prompt = await Next(prompts);
        }

        Assert.Equal(game.Alice.Id, prompt.PlayerId);
        await game.ConcedeAsync(game.Alice.Id).WaitAsync(HangGuard.Bound);

        Assert.True(game.Alice.HasLost);
        Assert.True(game.LiveStack.IsEmpty);
        Assert.All(game.Seats.Skip(1), opponent =>
            Assert.False(Assert.IsAssignableFrom<Permanent>(opponent.Zones.Battlefield.CardsView.Single(p => p.Name == Creature)).IsTapped));
    }

    private static GameFacade Position()
    {
        var alice = new Seat(Hand: [Spell], Battlefield: ["Island", "Island", "Island", "Island", Creature]);
        return LiveTable.Create(alice, new Seat(Battlefield: [Creature, Bounce]),
            new Seat(Battlefield: [Creature]), new Seat(Battlefield: [Creature])).Facade;
    }

    private static async Task<(string Fingerprint, Guid[] Taps)> Finish(GameFacade game, Channel<PromptDto> prompts,
        PromptDto prompt, Action<string> snapshot)
    {
        var taps = new List<Guid>();
        game.EventBus.Subscribe<PermanentTappedEvent>(tap =>
        {
            if (tap.Permanent.Name == Creature) taps.Add(tap.Permanent.InstanceId);
        });
        while (!game.LiveStack.IsEmpty || prompt.LegalActions is null
            || !game.Alice.Zones.Graveyard.CardsView.Any(card => card.Name == Spell))
        {
            GameCommand command;
            if (prompt.ModeOptions is { Count: > 0 })
            {
                snapshot("modes");
                var choices = prompt.ChoiceOptions!;
                command = new ChoiceCommand(prompt.ChoiceView!.Kind,
                    [choices.Single(o => o.Label.Contains("Tap all creatures", StringComparison.Ordinal)).Id,
                     choices.Single(o => o.Label.Contains("Return target permanent", StringComparison.Ordinal)).Id]);
            }
            else if (prompt.ExpectedKinds.Contains(nameof(ChooseTargetsCommand)))
            {
                snapshot("target");
                command = new ChooseTargetsCommand([prompt.Candidates!.Single(candidate => candidate.Name == Bounce).InstanceId]);
            }
            else if (prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand)))
                command = new ChooseManaCommand([]);
            else if (CastFromHand(game, prompt) is { } cast)
                command = cast;
            else
            {
                if (!game.LiveStack.IsEmpty && prompt.PlayerId == game.Alice.Id) snapshot("stack");
                command = SnapshotReplayTests.NextCommand(game, prompt);
            }

            await game.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
            prompt = await Next(prompts);
        }

        Assert.False(Assert.IsAssignableFrom<Permanent>(game.Alice.Zones.Battlefield.CardsView.Single(p => p.Name == Creature)).IsTapped);
        Assert.Contains(game.Bob.Zones.Hand.CardsView, card => card.Name == Bounce);
        Assert.Equal(3, taps.Count);
        return (StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true), [.. taps]);
    }

    private static CastSpellCommand? CastFromHand(GameFacade game, PromptDto prompt) =>
        prompt.PlayerId == game.Alice.Id && game.LiveStack.IsEmpty && prompt.LegalActions?.CastOptions is { } options
        && options.FirstOrDefault(option => game.Alice.Zones.Hand.CardsView.Any(card => card.InstanceId == option.CardInstanceId)) is { } cast
            ? new CastSpellCommand(cast.CardInstanceId, [], null, null, cast.Id) : null;

    private static Task<PromptDto> Next(Channel<PromptDto> prompts) =>
        prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
}
