using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class DividedSpellStepsInAGameTests
{
    private const int Seed = 352984333;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SaveDuringSecondGroupOrDamageReplacementRestoresTheSameResolution(bool duringReplacement)
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var live = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var sub = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        var wall = Find(live, "Wall of Stone");
        var forest = Find(live, "Forest");
        var prompt = await StartCast(live, prompts);
        Assert.Equal(0, prompt.TargetsView!.MinTargets);
        prompt = await Reply(live, prompts, prompt, new ChooseTargetsCommand([wall.InstanceId, live.Alice.Id]));
        Assert.Equal(2, prompt.TargetsView!.MinTargets);
        Assert.Equal(2, prompt.TargetsView.MaxTargets);

        if (duringReplacement) prompt = await UntilReplacement(live, prompts, prompt);
        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        var replayPrompts = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(snapshot, Position,
            facade => facade.SubscribePrompts(next => replayPrompts.Writer.TryWrite(next))).WaitAsync(HangGuard.Bound);
        var restored = await Next(replayPrompts);
        while (replayPrompts.Reader.TryRead(out var later)) restored = later;
        Assert.Equal(prompt.PlayerId, restored.PlayerId);
        Assert.Equal(prompt.ExpectedKinds, restored.ExpectedKinds);
        Assert.Equal(prompt.ModeOptions, restored.ModeOptions);
        Assert.Equal((prompt.Candidates ?? []).Select(candidate => candidate.InstanceId),
            (restored.Candidates ?? []).Select(candidate => candidate.InstanceId));
        Assert.Equal(Fingerprint(live), Fingerprint(replay));

        var liveHits = new List<(Guid Target, int Damage)>();
        var replayHits = new List<(Guid Target, int Damage)>();
        live.EventBus.Subscribe<DamageDealtEvent>(hit => liveHits.Add((hit.TargetInstanceId, hit.Amount)));
        replay.EventBus.Subscribe<DamageDealtEvent>(hit => replayHits.Add((hit.TargetInstanceId, hit.Amount)));
        if (!duringReplacement)
        {
            prompt = await UntilReplacement(live, prompts, prompt);
            restored = await UntilReplacement(replay, replayPrompts, restored);
        }
        await Finish(live, prompts, prompt);
        await Finish(replay, replayPrompts, restored);

        Assert.Equal(liveHits, replayHits);
        Assert.Contains(liveHits, hit => hit.Target == wall.InstanceId && hit.Damage is 2 or 3);
        Assert.True(((Permanent)forest).IsTapped);
        Assert.Equal(2, live.Alice.Zones.Battlefield.CardsView.Count(card => card.Name == "Elemental Token"));
        Assert.Equal(Fingerprint(live), Fingerprint(replay));

        async Task<PromptDto> UntilReplacement(GameFacade facade, Channel<PromptDto> queue, PromptDto tap)
        {
            var next = await Reply(facade, queue, tap, new ChooseTargetsCommand([wall.InstanceId, forest.InstanceId]));
            Assert.Equal(4, next.DamageDivisionView!.TotalDamage);
            next = await Reply(facade, queue, next,
                new ChooseDamageDivisionCommand([new(wall.InstanceId, 3), new(live.Alice.Id, 1)]));
            while (next.ModeOptions is null)
                next = await Reply(facade, queue, next, Default(facade, next));
            return next;
        }
    }

    [Fact]
    public async Task AConcessionAtTheSecondGroupAbandonsTheAnnouncement()
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var live = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var sub = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        var damage = await StartCast(live, prompts);
        var tap = await Reply(live, prompts, damage, new ChooseTargetsCommand([live.Bob.Id]));
        Assert.Equal(2, tap.TargetsView!.MinTargets);

        await live.ConcedeAsync(live.Alice.Id).WaitAsync(HangGuard.Bound);

        var next = await Next(prompts);
        Assert.NotEqual(live.Alice.Id, next.PlayerId);
        Assert.True(live.Alice.HasLost);
        Assert.True(live.LiveStack.IsEmpty);
        Assert.All(live.Seats.Skip(1), player => Assert.Equal(20, player.LifeTotal));
    }

    private static async Task<PromptDto> StartCast(GameFacade game, Channel<PromptDto> prompts)
    {
        var opus = Assert.Single(game.Alice.Zones.Hand.CardsView, card => card.Name == Opus);
        await game.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 2, rng: new GameRandom(Seed));
        var prompt = await Next(prompts);
        while (prompt.LegalActions?.CastableCardIds.Contains(opus.InstanceId) != true)
            prompt = await Reply(game, prompts, prompt, Default(game, prompt));
        return await Reply(game, prompts, prompt, LiveTable.Cast(opus));
    }

    private static GameFacade Position() => LiveTable.Create(
        new Seat(Hand: [Opus], Battlefield: ["Island", "Mountain", "Mountain", "Mountain", "Mountain", "Mountain",
            "Mountain", "Mountain", "Furnace of Rath", "Anointed Procession"]),
        new Seat(Battlefield: ["Gisela, Blade of Goldnight", "Wall of Stone", "Forest"]),
        new Seat(), new Seat()).Facade;

    private static ICard Find(GameFacade facade, string name) =>
        facade.Bob.Zones.Battlefield.CardsView.Single(card => card.Name == name);

    private static async Task Finish(GameFacade facade, Channel<PromptDto> prompts, PromptDto prompt)
    {
        var next = await Reply(facade, prompts, prompt, new ChooseModeCommand(0));
        while (!facade.LiveStack.IsEmpty)
            next = await Reply(facade, prompts, next, Default(facade, next));
    }

    private static string Fingerprint(GameFacade facade) => StateFingerprint.Of(facade.Seats, facade.LiveStack,
        facade.Triggers.PendingCount, includeStackIdentity: true);

    private static GameCommand Default(GameFacade facade, PromptDto prompt) =>
        prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand)) ? new ChooseManaCommand([])
            : prompt.ModeOptions is not null ? new ChooseModeCommand(0) : SnapshotReplayTests.NextCommand(facade, prompt);

    private static Task<PromptDto> Next(Channel<PromptDto> queue) =>
        queue.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static async Task<PromptDto> Reply(GameFacade facade, Channel<PromptDto> queue, PromptDto prompt, GameCommand answer)
    {
        await facade.SubmitAsync(answer with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        return await Next(queue);
    }
}
