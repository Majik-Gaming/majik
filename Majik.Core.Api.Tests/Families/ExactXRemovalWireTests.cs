using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.Families.SecondEffects;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

public sealed class ExactXRemovalWireTests
{
    private const int Seed = 8601;

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task CorrectionsAndSnapshotsRetainTheExactTargetCount(int seats)
    {
        GameFacade Position() => Table(seats, mountains: 6, taxed: false).Facade;
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var live = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        var amount = await Begin(live, prompts);
        Assert.Equal(0, amount.MinX);
        Assert.Equal(3, amount.MaxX);
        await Reject(live, amount, new ChooseXCommand(int.MaxValue));
        var pending = Save(live);

        var request = await Answer(live, prompts, amount, new ChooseXCommand(2));
        AssertCount(request, 2);
        var offered = Offered(request);
        Assert.Equal(3, offered.Length);
        await Reject(live, request, new ChooseTargetsCommand([offered[0]]));
        await Reject(live, request, new ChooseTargetsCommand(offered));
        await Reject(live, request, new ChooseTargetsCommand([offered[0], offered[0]]));
        await Reject(live, request, new ChooseTargetsCommand([offered[0], Guid.Empty]));
        var stacked = await Cast(live, prompts, request, offered[..2]);
        var announced = Save(live);
        var expected = await Resolve(live, prompts, stacked);

        foreach (var (snapshot, needsX) in new[] { (pending, true), (announced, false) })
        {
            using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
            var replayPrompts = Channel.CreateUnbounded<PromptDto>();
            using var replay = await GameFacade.FromSnapshot(snapshot, Position,
                facade => facade.SubscribePrompts(prompt => replayPrompts.Writer.TryWrite(prompt))).WaitAsync(HangGuard.Bound);
            var restored = await Next(replayPrompts);
            while (replayPrompts.Reader.TryRead(out var newer)) restored = newer;
            if (needsX)
            {
                Assert.Equal(amount.MaxX, restored.MaxX);
                restored = await Answer(replay, replayPrompts, restored, new ChooseXCommand(2));
                AssertCount(restored, 2);
                Assert.Equal(offered, Offered(restored));
                restored = await Cast(replay, replayPrompts, restored, offered[..2]);
            }
            var spell = Assert.IsType<Spell>(replay.LiveStack.Top);
            Assert.Equal(2, spell.ChosenX);
            Assert.Equal(2, Assert.Single(spell.RetargetRequests!)!.MinTargets);
            Assert.Equal(expected, await Resolve(replay, replayPrompts, restored));
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [SecondEffectCase]
    public async Task TaxLowersThePayableXOnTheClientPrompt(int seats)
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var live = Table(seats, mountains: 3, taxed: true).Facade;
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        var amount = await Begin(live, prompts);

        Assert.Equal(1, amount.MaxX);
        var request = await Answer(live, prompts, amount, new ChooseXCommand(1));
        AssertCount(request, 1);
        var count = live.Bob.Zones.Battlefield.Count;
        var target = live.Bob.Zones.Battlefield.CardsView.Single(card => card.Name == "Ornithopter");
        var stacked = await Cast(live, prompts, request, [target.InstanceId]);
        await Resolve(live, prompts, stacked);

        Assert.Equal(count - 1, live.Bob.Zones.Battlefield.Count);
        Assert.Contains(target, live.Bob.Zones.Graveyard.GetCards());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task EitherAnnouncementPromptCanCancelTheCast(bool atX)
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var live = Table(2, mountains: 3, taxed: false).Facade;
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        var amount = await Begin(live, prompts);
        var prompt = atX ? amount : await Answer(live, prompts, amount, new ChooseXCommand(2));

        Assert.Contains(nameof(CancelCastCommand), prompt.ExpectedKinds);
        await Answer(live, prompts, prompt, new CancelCastCommand());

        Assert.True(live.LiveStack.IsEmpty);
        Assert.Contains(live.Alice.Zones.Hand.CardsView, card => card.Name == ExactXRemovalInAGameTests.Name);
    }

    [Fact]
    public async Task ADepartureReopensTheTargetOfferWithTheSameCount()
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        var table = LiveTable.Create(new Seat(Hand: [ExactXRemovalInAGameTests.Name],
            Battlefield: ["Mountain", "Mountain", "Mountain"]),
            new Seat(Battlefield: ["Ornithopter"]), new Seat(Battlefield: ["Mind Stone", "Memnite"]), new Seat());
        using var live = table.Facade;
        var leavingTarget = table.Bob.Zones.Battlefield.CardsView.Single().InstanceId;
        var remainingTargets = table.Carol.Zones.Battlefield.CardsView.Select(card => card.InstanceId).ToArray();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        var amount = await Begin(live, prompts);
        var request = await Answer(live, prompts, amount, new ChooseXCommand(2));
        AssertCount(request, 2);

        Task? departure = null;
        var remote = live.RemoteAgentOf(table.Alice.Id);
        remote.BeforeAnswerPickupForTest = () =>
        {
            remote.BeforeAnswerPickupForTest = null;
            departure = live.ConcedeAsync(table.Bob.Id);
            return Task.CompletedTask;
        };
        var refreshed = await Answer(live, prompts, request, new ChooseTargetsCommand([leavingTarget, remainingTargets[0]]));
        await Assert.IsAssignableFrom<Task>(departure).WaitAsync(HangGuard.Bound);

        AssertCount(refreshed, 2);
        Assert.DoesNotContain(leavingTarget, Offered(refreshed));
        Assert.Equal(remainingTargets.Order(), Offered(refreshed).Order());
        var stacked = await Cast(live, prompts, refreshed, remainingTargets);
        await Resolve(live, prompts, stacked);
        Assert.Equal(2, table.Carol.Zones.Graveyard.Count);
    }

    private static LiveTable Table(int seats, int mountains, bool taxed)
    {
        var alice = new Seat(Hand: [ExactXRemovalInAGameTests.Name], Battlefield: [.. Enumerable.Repeat("Mountain", mountains)]);
        var bob = new Seat(Battlefield: taxed
            ? ["Ornithopter", "Mind Stone", "Memnite", "Sphere of Resistance"]
            : ["Ornithopter", "Mind Stone", "Memnite"]);
        return seats == 2 ? LiveTable.Create(alice, bob) : LiveTable.Create(alice, bob, new Seat(), new Seat());
    }

    private static async Task<PromptDto> Begin(GameFacade game, Channel<PromptDto> prompts)
    {
        await game.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(Seed));
        var removal = game.Alice.Zones.Hand.CardsView.Single(card => card.Name == ExactXRemovalInAGameTests.Name);
        var prompt = await Next(prompts);
        while (!prompt.ExpectedKinds.Contains(nameof(ChooseXCommand)))
        {
            Assert.Null(prompt.TargetsView);
            var command = prompt.PlayerId == game.Alice.Id && prompt.LegalActions?.CastableCardIds.Contains(removal.InstanceId) == true
                ? LiveTable.Cast(removal) : SnapshotReplayTests.NextCommand(game, prompt);
            prompt = await Answer(game, prompts, prompt, command);
        }
        return prompt;
    }

    private static async Task<PromptDto> Cast(GameFacade game, Channel<PromptDto> prompts, PromptDto request, Guid[] picks)
    {
        var payment = await Answer(game, prompts, request, new ChooseTargetsCommand(picks));
        Assert.Contains(nameof(ChooseManaCommand), payment.ExpectedKinds);
        return await Answer(game, prompts, payment, new ChooseManaCommand([]));
    }

    private static async Task<string> Resolve(GameFacade game, Channel<PromptDto> prompts, PromptDto prompt)
    {
        while (!game.LiveStack.IsEmpty)
            prompt = await Answer(game, prompts, prompt, new PassPriorityCommand());
        return StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);
    }

    private static void AssertCount(PromptDto prompt, int count)
    {
        var view = Assert.IsType<TargetsViewDto>(prompt.TargetsView);
        Assert.Equal(count, view.MinTargets);
        Assert.Equal(count, view.MaxTargets);
    }

    private static Guid[] Offered(PromptDto prompt) => prompt.Candidates!.Select(candidate => candidate.InstanceId).ToArray();

    private static GameSnapshot Save(GameFacade game) =>
        JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(game.SaveSnapshot()))!;

    private static Task<PromptDto> Next(Channel<PromptDto> prompts) =>
        prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static Task Reject(GameFacade game, PromptDto prompt, GameCommand command) =>
        Assert.ThrowsAnyAsync<InvalidOperationException>(() =>
            game.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound));

    private static async Task<PromptDto> Answer(GameFacade game, Channel<PromptDto> prompts, PromptDto prompt, GameCommand command)
    {
        await game.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        return await Next(prompts);
    }
}
