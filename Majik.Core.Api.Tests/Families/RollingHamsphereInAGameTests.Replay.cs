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

public sealed partial class RollingHamsphereInAGameTests
{
    [Fact]
    public async Task SnapshotsAtTargetAnnouncementAndOnTheStackReplayTheSameAttackFiring()
    {
        const int seed = 6281;
        static GameFacade Position() => LiveTable.CreateCommander(
            new Seat(Battlefield: [Bello, Hamsphere, "Universal Automaton"]), Bello, new Seat(), Bello).Facade;

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(seed));
        var source = live.Alice.Zones.Battlefield.CardsView.Single(card => card.Name == Hamsphere);
        var prompt = await Next(prompts);
        while (!prompt.ExpectedKinds.Contains(nameof(ChooseTargetsCommand)))
        {
            var command = prompt.ExpectedKinds.Contains(nameof(DeclareAttackersCommand))
                ? new DeclareAttackersCommand([new(source.InstanceId, live.Bob.Id)])
                : SnapshotReplayTests.NextCommand(live, prompt);
            prompt = await Answer(live, prompts, prompt, command);
        }

        var selecting = Save(live);
        prompt = await Choose(live, prompts, prompt);
        var stacked = Save(live);
        var expected = await Resolve(live, prompts, prompt);

        foreach (var (snapshot, atTargetPrompt) in new[] { (selecting, true), (stacked, false) })
        {
            using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
            var repeated = Channel.CreateUnbounded<PromptDto>();
            using var replay = await GameFacade.FromSnapshot(snapshot, Position,
                game => game.SubscribePrompts(value => repeated.Writer.TryWrite(value))).WaitAsync(HangGuard.Bound);
            var restored = await Next(repeated);
            while (repeated.Reader.TryRead(out var latest)) restored = latest;
            if (atTargetPrompt) restored = await Choose(replay, repeated, restored);
            Assert.Equal(expected, await Resolve(replay, repeated, restored));
        }
    }

    private static Task<PromptDto> Choose(GameFacade game, Channel<PromptDto> prompts, PromptDto prompt)
    {
        Assert.Contains(nameof(ChooseTargetsCommand), prompt.ExpectedKinds);
        Assert.Equal(game.Alice.Id, prompt.PlayerId);
        Assert.Contains(prompt.PlayerCandidates!, candidate => candidate.Id == game.Bob.Id);
        Assert.Equal((1, 1), (prompt.TargetsView!.MinTargets, prompt.TargetsView.MaxTargets));
        return Answer(game, prompts, prompt, new ChooseTargetsCommand([game.Bob.Id]));
    }

    private static async Task<string> Resolve(GameFacade game, Channel<PromptDto> prompts, PromptDto prompt)
    {
        var firing = Assert.IsType<TriggeredAbility>(game.LiveStack.Top);
        Assert.Equal(Hamsphere, Assert.IsAssignableFrom<Permanent>(firing.Source).Name);
        Assert.Same(game.Bob, Assert.Single(Assert.Single(firing.ChosenTargets)));
        var hand = game.Alice.Zones.Hand.Count;
        Assert.Single(Hamsters(game.Alice));
        while (!game.LiveStack.IsEmpty)
            prompt = await Answer(game, prompts, prompt, new PassPriorityCommand());

        Assert.Equal(36, game.Bob.LifeTotal);
        Assert.Equal(4, Hamsters(game.Alice).Length);
        Assert.Equal(hand, game.Alice.Zones.Hand.Count);
        return StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);
    }

    private static GameSnapshot Save(GameFacade game) =>
        JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(game.SaveSnapshot()))!;

    private static Task<PromptDto> Next(Channel<PromptDto> prompts) =>
        prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static async Task<PromptDto> Answer(GameFacade game, Channel<PromptDto> prompts, PromptDto prompt, GameCommand answer)
    {
        await game.SubmitAsync(answer with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        return await Next(prompts);
    }
}
