using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

public sealed class TapOrUntapReplayTests
{
    private const int Seed = 348945747;

    [Fact]
    public async Task TheControllerCanReplayTheChoiceOrChooseDifferently()
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        var table = Position();
        using var live = table.Facade;
        var bears = Target(table);
        var liveTaps = Taps(live, bears.InstanceId);
        GameSnapshot? snapshot = null;
        PromptDto? original = null;
        SandboxGame? pendingFork = null;
        table.Observe = prompt =>
        {
            if (!IsResolution(prompt)) return;
            original = prompt;
            Assert.Equal(table.Alice.Id, prompt.PlayerId);
            Assert.Equal("Tap or untap Grizzly Bears", prompt.Label);
            Assert.Equal(["Tap", "Do nothing"], prompt.ChoiceOptions!.Select(option => option.Label));
            Assert.Null(prompt.ModeOptions);
            snapshot = live.SaveSnapshot();
            pendingFork = SandboxGame.From(live.Seats, new GameRandom(Seed), _ => new ScriptedAgent { PlainAnswers = true },
                live.LiveStack, live.Game.Services.TurnState);
            Assert.False(((Permanent)pendingFork.Game.TryGet(bears.Ref)!).IsTapped);
        };
        table.ChoiceAnswer = prompt => IsResolution(prompt) ? Answer(prompt, "Tap") : null;
        await CastTwiddle(table);

        Assert.Empty(table.Problems);
        Assert.NotNull(original);
        Assert.NotNull(snapshot);
        Assert.NotNull(pendingFork);
        Assert.True(bears.IsTapped);
        Assert.Single(liveTaps);
        Assert.False(((Permanent)pendingFork.Game.TryGet(bears.Ref)!).IsTapped);

        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(snapshot))!;
        foreach (var answer in new[] { "Tap", "Do nothing" })
        {
            using var branchIds = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
            var prompts = Channel.CreateUnbounded<PromptDto>();
            List<Guid> replayTaps = [];
            using var replay = await GameFacade.FromSnapshot(saved, () => Position().Facade, facade =>
            {
                replayTaps = Taps(facade, bears.InstanceId);
                facade.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
            }).WaitAsync(HangGuard.Bound);
            var choice = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
            while (!IsResolution(choice))
                choice = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
            Assert.Equal(original.PlayerId, choice.PlayerId);
            Assert.Equal(original.Label, choice.Label);
            Assert.Equal(original.ChoiceOptions, choice.ChoiceOptions);
            await replay.SubmitAsync(Answer(choice, answer) with { PlayerId = choice.PlayerId }).WaitAsync(HangGuard.Bound);
            var next = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
            Assert.Contains(nameof(PassPriorityCommand), next.ExpectedKinds);
            var replayedBears = (Permanent)Assert.Single(replay.Bob.Zones.Battlefield.CardsView, card => card.InstanceId == bears.InstanceId);
            Assert.Equal(answer == "Tap", replayedBears.IsTapped);
            Assert.Equal(answer == "Tap" ? liveTaps : [], replayTaps);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ADepartureDiscardsThePendingAnswerAndReoffersOnlyForASurvivingTarget(bool ownerLeaves)
    {
        var table = Position();
        using var live = table.Facade;
        var target = Target(table);
        Task? departure = null;
        PromptDto? retired = null;
        table.CancelPrompt = prompt => ReferenceEquals(prompt, retired);
        table.ChoiceAnswer = prompt => IsResolution(prompt) ? Answer(prompt, "Tap") : null;
        var choices = 0;
        table.Observe = prompt =>
        {
            if (!IsResolution(prompt)) return;
            Assert.Equal(table.Alice.Id, prompt.PlayerId);
            choices++;
            if (choices != 1) return;
            retired = prompt;
            departure = live.ConcedeAsync((ownerLeaves ? table.Bob : table.Carol).Id);
        };
        await CastTwiddle(table);

        Assert.Empty(table.Problems);
        Assert.NotNull(departure);
        await departure.WaitAsync(HangGuard.Bound);
        Assert.Equal(ownerLeaves ? 1 : 2, choices);
        Assert.Equal(!ownerLeaves, target.IsPresentOnBattlefield);
        Assert.Equal(!ownerLeaves, target.IsTapped);
    }

    private static LiveTable Position()
    {
        var table = LiveTable.Create(new Seat(Hand: ["Twiddle"], Battlefield: ["Island"]),
            new Seat(Battlefield: ["Grizzly Bears"]), new Seat());
        table.Seed = Seed;
        table.KeepOpeningHands = true;
        return table;
    }

    private static Permanent Target(LiveTable table) => (Permanent)table.In(table.Bob, ZoneType.Battlefield, "Grizzly Bears");

    private static Task CastTwiddle(LiveTable table)
    {
        table.PreferTargets.Add(Target(table).InstanceId);
        var spell = table.In(table.Alice, ZoneType.Hand, "Twiddle");
        return table.RunAsync(table.InMain(() => LiveTable.Cast(spell)));
    }

    private static bool IsResolution(PromptDto prompt) =>
        prompt.ChoiceView is not null && prompt.Label?.Contains("Tap or untap Grizzly Bears", StringComparison.Ordinal) == true;

    private static ChoiceCommand Answer(PromptDto prompt, string action) =>
        new(prompt.ChoiceView!.Kind, [Assert.Single(prompt.ChoiceOptions!, option => option.Label == action).Id]);

    private static List<Guid> Taps(GameFacade facade, Guid target)
    {
        List<Guid> taps = [];
        facade.EventBus.Subscribe<PermanentTappedEvent>(e =>
        {
            if (e.Permanent.InstanceId == target) taps.Add(e.Permanent.InstanceId);
        });
        return taps;
    }
}
