using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class PathOfDiscoveryInAGameTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public async Task AStackedOrResolvingFourthSeatFiringReplaysItsExactEntrantAndPublicReveal(
        bool atChoice, bool keepOnTop)
    {
        const int seed = 18563;
        static GameFacade Table() => LiveTable.Create(new Seat(), new Seat(), new Seat(),
            new Seat(Hand: ["Grizzly Bears"], Battlefield: [Path, "Forest", "Forest"],
                Library: [.. Enumerable.Repeat("Hill Giant", 15)], Wastes: 0)).Facade;

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = Table();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var livePrompts = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        var caster = live.Seats[3];
        var entrant = (Permanent)caster.Zones.Hand.CardsView.Single(card => card.Name == "Grizzly Bears");
        await live.StartFullGameAsync(firstPlayerSlot: 3, maxTurns: 1, rng: new GameRandom(seed));
        var priority = await ReplayPrompt(prompts);
        while (live.LiveStack.Top is not TriggeredAbility)
        {
            var cast = priority.PlayerId == caster.Id && entrant.Zone == ZoneType.Hand
                && live.CurrentPhase == StepStateType.PreCombatMain && priority.ExpectedKinds.Contains(nameof(CastSpellCommand));
            priority = await ReplayAnswer(live, prompts, priority, cast
                ? new CastSpellCommand(entrant.InstanceId, [], null, null) : ReplayDefault(live, priority));
        }
        var firing = Assert.IsType<TriggeredAbility>(live.LiveStack.Top);
        var top = caster.Zones.Library.CardsView[0];
        Assert.Equal(entrant.Ref, firing.TriggeringObject!.Object);
        var reveals = new List<CardRevealedEvent>();
        live.Game.Services.EventBus.Subscribe<CardRevealedEvent>(reveals.Add);
        if (atChoice) priority = await ReachExploreChoice(live, prompts, priority);
        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;

        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var repeat = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(saved, Table,
            facade => facade.SubscribePrompts(prompt => repeat.Writer.TryWrite(prompt))).WaitAsync(HangGuard.Bound);
        var restoredPriority = await ReplayPrompt(repeat);
        while (repeat.Reader.TryRead(out var newer)) restoredPriority = newer;
        Assert.Equal(priority.ExpectedKinds, restoredPriority.ExpectedKinds);
        Assert.Equal(priority.PlayerId, restoredPriority.PlayerId);
        var restored = Assert.IsType<TriggeredAbility>(
            atChoice ? replay.LiveStack.CurrentlyResolving : replay.LiveStack.Top);
        var restoredEntrant = Assert.IsAssignableFrom<Permanent>(restored.TriggeringObject!.Card);
        Assert.Equal(firing.SourceObject, restored.SourceObject);
        Assert.Equal(entrant.Ref, restored.TriggeringObject.Object);
        Assert.Same(replay.Seats[3], restored.Controller);
        var restoredTop = replay.Seats[3].Zones.Library.CardsView[0];
        Assert.Equal(top.InstanceId, restoredTop.InstanceId);

        var replayReveals = new List<CardRevealedEvent>();
        replay.Game.Services.EventBus.Subscribe<CardRevealedEvent>(replayReveals.Add);
        if (atChoice)
            Assert.All(replay.Seats, player => Assert.True(HiddenZoneReveals.GrantsSight(restoredTop, player)));
        await FinishExplore(live, prompts, priority, entrant, top, keepOnTop);
        await FinishExplore(replay, repeat, restoredPriority, restoredEntrant, restoredTop, keepOnTop);

        Assert.Same(top, Assert.Single(reveals).Card);
        if (!atChoice) Assert.Same(restoredTop, Assert.Single(replayReveals).Card);
        Assert.Equal(live.Seats[3].Zones.Library.CardsView.Select(card => card.InstanceId),
            replay.Seats[3].Zones.Library.CardsView.Select(card => card.InstanceId));
        Assert.Equal(live.Seats[3].Zones.Graveyard.CardsView.Select(card => card.InstanceId),
            replay.Seats[3].Zones.Graveyard.CardsView.Select(card => card.InstanceId));
    }

    private static async Task FinishExplore(GameFacade game, Channel<PromptDto> prompts, PromptDto priority,
        Permanent entrant, ICard top, bool keepOnTop)
    {
        var choice = await ReachExploreChoice(game, prompts, priority);
        Assert.Equal(game.Seats[3].Id, choice.PlayerId);
        Assert.All(game.Seats, player => Assert.True(HiddenZoneReveals.GrantsSight(top, player)));
        Assert.Equal(1, ExploreCounters(entrant));
        await ReplayAnswer(game, prompts, choice, new ChoiceCommand("YesNo", [], YesNo: keepOnTop));
        Assert.Equal(keepOnTop ? ZoneType.Library : ZoneType.Graveyard, top.Zone);
        Assert.False(HiddenZoneReveals.GrantsSight(top, game.Bob));
    }

    private static async Task<PromptDto> ReachExploreChoice(GameFacade game, Channel<PromptDto> prompts, PromptDto priority)
    {
        while (priority.ChoiceView?.Kind != "YesNo")
            priority = await ReplayAnswer(game, prompts, priority, ReplayDefault(game, priority));
        return priority;
    }

    private static GameCommand ReplayDefault(GameFacade game, PromptDto prompt) =>
        prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand)) ? new ChooseManaCommand([])
        : SnapshotReplayTests.NextCommand(game, prompt);

    private static Task<PromptDto> ReplayPrompt(Channel<PromptDto> prompts) =>
        prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static async Task<PromptDto> ReplayAnswer(GameFacade game, Channel<PromptDto> prompts,
        PromptDto prompt, GameCommand answer)
    {
        await game.SubmitAsync(answer with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        return await ReplayPrompt(prompts);
    }
}
