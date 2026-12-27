using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using StackSpell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class FixedDividedDamageInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheWireRefusesIllegalAnnouncementsAndReplaysAValidDivision(int seats)
    {
        const int seed = 350978310;
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = Position(seats);
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        var targets = await Start(live, prompts, seed);
        Assert.Equal(0, targets.TargetsView!.MinTargets);
        Assert.Equal(4, targets.TargetsView.MaxTargets);
        var walls = live.Bob.Zones.Battlefield.CardsView.Select(card => card.InstanceId).ToArray();
        var count = live.Log.Count;
        await Refuse(live, new ChooseTargetsCommand([walls[0], walls[0]]), "same target twice");
        await Refuse(live, new ChooseTargetsCommand([.. walls, live.Alice.Id, live.Bob.Id]), "at most 4");
        Assert.Equal(count, live.Log.Count);

        var division = await Answer(live, prompts, targets, new ChooseTargetsCommand([walls[0], live.Bob.Id]));
        Assert.Equal(4, division.DamageDivisionView!.TotalDamage);
        Assert.Equal(new[] { walls[0], live.Bob.Id }, division.DamageDivisionView.Targets.Select(target => target.TargetId));
        count = live.Log.Count;
        await Refuse(live, Split(walls[0], live.Bob.Id, 4, 0), "at least 1");
        await Refuse(live, Split(walls[0], live.Bob.Id, 3, 2), "add up to 5");
        await Refuse(live, Split(walls[0], walls[0], 3, 1), "duplicate recipient");
        Assert.Equal(count, live.Log.Count);

        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        var replayPrompts = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(saved, () => Position(seats),
            facade => facade.SubscribePrompts(prompt => replayPrompts.Writer.TryWrite(prompt))).WaitAsync(HangGuard.Bound);
        var restored = await Next(replayPrompts);
        while (replayPrompts.Reader.TryRead(out var later)) restored = later;
        Assert.Equal(division.ExpectedKinds, restored.ExpectedKinds);
        Assert.Equal(division.PlayerId, restored.PlayerId);
        Assert.Equal(division.DamageDivisionView.Targets, restored.DamageDivisionView!.Targets);
        Assert.Equal(Fingerprint(live), Fingerprint(replay));
        await Refuse(replay, Split(walls[0], replay.Bob.Id, 4, 0), "at least 1");
        Assert.Equal(count, replay.Log.Count);

        var answer = Split(walls[0], live.Bob.Id, 3, 1);
        var originalHits = await Deal(live, prompts, division, answer);
        var replayedHits = await Deal(replay, replayPrompts, restored, answer);
        Assert.Equal(new[] { (walls[0], 3), (live.Bob.Id, 1) }, originalHits.Select(hit => (hit.Target, hit.Amount)));
        Assert.Equal(originalHits, replayedHits);
        Assert.Equal(Fingerprint(live), Fingerprint(replay));

        var played = live.SaveSnapshot();
        var corrupt = played with
        {
            Log = played.Log.Select(entry => entry.Command is ChooseDamageDivisionCommand chosen
                ? entry with { Command = Split(walls[0], live.Bob.Id, 2, 1) with { PlayerId = chosen.PlayerId } }
                : entry).ToArray(),
        };
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            GameFacade.FromSnapshot(corrupt, () => Position(seats)).WaitAsync(HangGuard.Bound));
        Assert.Contains("add up to 3", error.Message, StringComparison.Ordinal);

        static async Task Refuse(GameFacade game, GameCommand command, string message)
        {
            var agent = game.AliceAgent();
            var pending = agent.PendingPayload;
            Assert.NotNull(pending);
            var problem = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                game.SubmitAsync(command with { PlayerId = game.Alice.Id }).WaitAsync(HangGuard.Bound));
            Assert.Contains(message, problem.Message, StringComparison.Ordinal);
            Assert.True(agent.HasPending);
            Assert.Same(pending, agent.PendingPayload);
        }
    }

    [Fact]
    public async Task ATargetConcedingDuringDivisionRefreshesTheTargets()
    {
        const int seed = 7;
        using var live = Position(4);
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        var targets = await Start(live, prompts, seed);
        var other = live.Seats[2];
        var division = await Answer(live, prompts, targets, new ChooseTargetsCommand([live.Bob.Id, other.Id]));
        Assert.NotNull(division.DamageDivisionView);
        await live.ConcedeAsync(other.Id).WaitAsync(HangGuard.Bound);
        var refreshed = await Next(prompts);
        Assert.NotNull(refreshed.TargetsView);
        Assert.DoesNotContain(refreshed.PlayerCandidates!, candidate => candidate.Id == other.Id);
        var nextDivision = await Answer(live, prompts, refreshed, new ChooseTargetsCommand([live.Bob.Id]));
        Assert.Single(nextDivision.DamageDivisionView!.Targets);
        var next = await Answer(live, prompts, nextDivision, new ChooseDamageDivisionCommand([new(live.Bob.Id, 4)]));
        while (live.LiveStack.Top is not StackSpell)
            next = await Answer(live, prompts, next, DefaultCommand(live, next));
        Assert.Equal(4, Assert.Single(Assert.IsType<StackSpell>(live.LiveStack.Top).ChosenDamageDivision!).Amount);
        while (!live.LiveStack.IsEmpty) next = await Answer(live, prompts, next, new PassPriorityCommand());
        Assert.True(other.HasLost);
        Assert.Equal(16, live.Bob.LifeTotal);
    }

    [Fact]
    public async Task TheCasterConcedingDuringDivisionDealsNothingAndTheGameGoesOn()
    {
        using var live = Position(4);
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        var targets = await Start(live, prompts, seed: 11);
        var division = await Answer(live, prompts, targets, new ChooseTargetsCommand([live.Bob.Id, live.Seats[2].Id]));
        Assert.NotNull(division.DamageDivisionView);
        await live.ConcedeAsync(live.Alice.Id).WaitAsync(HangGuard.Bound);
        var next = await Next(prompts);
        Assert.NotEqual(live.Alice.Id, next.PlayerId);
        // CR 800.4a: the spell being cast leaves with its caster.
        Assert.True(live.Alice.HasLost);
        Assert.True(live.LiveStack.IsEmpty);
        Assert.All(live.Seats.Skip(1), seat => Assert.Equal((false, 20), (seat.HasLost, seat.LifeTotal)));
    }

    private static GameFacade Position(int seats) => LiveTable.CreateWithRepository(EmbeddedCardRepository.Shared,
        [new Seat(Hand: ["Pyrotechnics"], Battlefield: ["Mountain", "Mountain", "Mountain", "Mountain", "Mountain"]),
            new Seat(Battlefield: ["Wall of Stone", "Wall of Stone", "Wall of Stone"]),
            .. Enumerable.Repeat(new Seat(), seats - 2)]).Facade;

    private static async Task<PromptDto> Start(GameFacade game, Channel<PromptDto> prompts, int seed)
    {
        var card = Assert.Single(game.Alice.Zones.Hand.CardsView, candidate => candidate.Name == "Pyrotechnics");
        await game.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(seed));
        var prompt = await Next(prompts);
        while (prompt.LegalActions?.CastableCardIds.Contains(card.InstanceId) != true)
            prompt = await Answer(game, prompts, prompt, DefaultCommand(game, prompt));
        return await Answer(game, prompts, prompt, LiveTable.Cast(card));
    }

    private static ChooseDamageDivisionCommand Split(Guid first, Guid second, int firstAmount, int secondAmount) =>
        new([new(first, firstAmount), new(second, secondAmount)]);

    private static async Task<(Guid Source, Guid Target, int Amount)[]> Deal(GameFacade game,
        Channel<PromptDto> prompts, PromptDto prompt, ChooseDamageDivisionCommand split)
    {
        var hits = new List<(Guid, Guid, int)>();
        game.EventBus.Subscribe<DamageDealtEvent>(hit => hits.Add((hit.SourceInstanceId, hit.TargetInstanceId, hit.Amount)));
        prompt = await Answer(game, prompts, prompt, split);
        while (game.LiveStack.Top is not StackSpell)
            prompt = await Answer(game, prompts, prompt, DefaultCommand(game, prompt));
        while (!game.LiveStack.IsEmpty)
            prompt = await Answer(game, prompts, prompt, DefaultCommand(game, prompt));
        return [.. hits];
    }

    private static GameCommand DefaultCommand(GameFacade game, PromptDto prompt) =>
        prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand)) ? new ChooseManaCommand([])
            : SnapshotReplayTests.NextCommand(game, prompt);

    private static string Fingerprint(GameFacade game) => StateFingerprint.Of(game.Seats, game.LiveStack,
        game.Triggers.PendingCount, includeStackIdentity: true);

    private static Task<PromptDto> Next(Channel<PromptDto> prompts) => prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static async Task<PromptDto> Answer(GameFacade game, Channel<PromptDto> prompts, PromptDto prompt, GameCommand command)
    {
        await game.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        return await Next(prompts);
    }
}
