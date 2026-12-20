using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class LinkedAnchorChoiceInAGameTests
{
    private const int Seed = 349059512;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnEntryChoiceAndAWaitingTargetAnnouncementReplayInPlace(bool saveAtTarget)
    {
        static GameFacade Position() =>
            LiveTable.Create(new Seat(), new Seat(Battlefield: ["Goblin Piker"]), new Seat(),
                new Seat(Hand: [Siege, "Day of Judgment"],
                    Battlefield: ["Mountain", "Plains", "Plains", "Plains", "Plains", "Plains", "Plains", "Plains", "Grizzly Bears"])).Facade;

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var live = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(next => prompts.Writer.TryWrite(next));
        await live.StartFullGameAsync(firstPlayerSlot: 3, maxTurns: 3, rng: new GameRandom(Seed));
        var active = live.Seats[3];
        var siege = (Card)active.Zones.Hand.GetCards().Single(card => card.Name == Siege);
        var prompt = await Next(prompts);
        while (live.CurrentPhase != StepStateType.PreCombatMain || prompt.PlayerId != active.Id
               || !prompt.ExpectedKinds.Contains(nameof(CastSpellCommand)))
            prompt = await Answer(live, prompts, prompt, Reply(live, prompt));
        prompt = await Answer(live, prompts, prompt, LiveTable.Cast(siege));
        while (prompt.ChoiceOptions?.Any(option => option.Label == Dragons) != true)
            prompt = await Answer(live, prompts, prompt, Reply(live, prompt));

        CheckChoice(prompt, active.Id);
        Assert.Equal(ZoneType.Stack, siege.Zone);
        Assert.Null(siege.ChoicesMade?.AnchorWord);
        if (saveAtTarget) prompt = await ChooseAndSweep(live, prompts, prompt);
        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        var expected = await Finish(live, prompts, prompt, saveAtTarget);

        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        var repeats = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(saved, Position,
            facade => facade.SubscribePrompts(next => repeats.Writer.TryWrite(next))).WaitAsync(HangGuard.Bound);
        var restored = await Next(repeats);
        while (repeats.Reader.TryRead(out var later)) restored = later;
        Assert.Equal(prompt.PlayerId, restored.PlayerId);
        Assert.Equal(prompt.ExpectedKinds, restored.ExpectedKinds);
        Assert.Equal(prompt.Label, restored.Label);
        if (!saveAtTarget) CheckChoice(restored, active.Id);
        Assert.Equal(expected, await Finish(replay, repeats, restored, saveAtTarget));
    }

    private static void CheckChoice(PromptDto prompt, Guid controller)
    {
        Assert.Equal(controller, prompt.PlayerId);
        Assert.Equal([Khans, Dragons], prompt.ChoiceOptions!.Select(option => option.Label));
        Assert.Contains(nameof(ChoiceCommand), prompt.ExpectedKinds);
        Assert.DoesNotContain(nameof(ChooseModeCommand), prompt.ExpectedKinds);
        Assert.DoesNotContain(nameof(PassPriorityCommand), prompt.ExpectedKinds);
    }

    private static async Task<PromptDto> ChooseAndSweep(GameFacade game, Channel<PromptDto> prompts, PromptDto prompt)
    {
        var active = game.Seats[3];
        CheckChoice(prompt, active.Id);
        var dragons = prompt.ChoiceOptions!.Single(option => option.Label == Dragons).Id;
        prompt = await Answer(game, prompts, prompt, new ChoiceCommand("PickOne", [dragons]));
        var siege = (Card)active.Zones.Battlefield.GetCards().Single(card => card.Name == Siege);
        Assert.Equal(EntryAnchor.Dragons, siege.ChoicesMade?.AnchorWord?.Word);
        var sweeper = active.Zones.Hand.GetCards().Single(card => card.Name == "Day of Judgment");
        while (prompt.PlayerId != active.Id || game.CurrentPhase != StepStateType.PreCombatMain
            || !prompt.ExpectedKinds.Contains(nameof(CastSpellCommand)) || !game.LiveStack.IsEmpty)
            prompt = await Answer(game, prompts, prompt, Reply(game, prompt));
        prompt = await Answer(game, prompts, prompt, LiveTable.Cast(sweeper));
        while (!prompt.ExpectedKinds.Contains(nameof(ChooseTargetsCommand)))
            prompt = await Answer(game, prompts, prompt, Reply(game, prompt));
        return prompt;
    }

    private static async Task<string> Finish(GameFacade game, Channel<PromptDto> prompts, PromptDto prompt, bool atTarget)
    {
        if (!atTarget) prompt = await ChooseAndSweep(game, prompts, prompt);
        var active = game.Seats[3];
        Assert.Equal(active.Id, prompt.PlayerId);
        Assert.Contains(nameof(ChooseTargetsCommand), prompt.ExpectedKinds);
        var target = game.Bob;
        var life = target.LifeTotal;
        prompt = await Answer(game, prompts, prompt, new ChooseTargetsCommand([target.Id]));
        var firing = Assert.IsType<TriggeredAbility>(game.LiveStack.Top);
        var siege = (Card)active.Zones.Battlefield.GetCards().Single(card => card.Name == Siege);
        Assert.Equal(siege.Ref, firing.SourceObject);
        while (!game.LiveStack.IsEmpty)
            prompt = await Answer(game, prompts, prompt, Reply(game, prompt));
        Assert.Equal(life - 1, target.LifeTotal);
        Assert.Single(game.SaveSnapshot().Log, entry => entry.Command is ChoiceCommand);
        return StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);
    }

    private static GameCommand Reply(GameFacade game, PromptDto prompt) =>
        prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand)) ? new ChooseManaCommand([])
        : SnapshotReplayTests.NextCommand(game, prompt);

    private static Task<PromptDto> Next(Channel<PromptDto> prompts) =>
        prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static async Task<PromptDto> Answer(GameFacade game, Channel<PromptDto> prompts, PromptDto prompt, GameCommand answer)
    {
        await game.SubmitAsync(answer with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        return await Next(prompts);
    }

    [Fact]
    public async Task AStackedDepartureFiringForksAfterTheSiegeHasLeft()
    {
        using var game = new TestGame();
        var siege = await CastSiege(game, game.Alice, Dragons);
        var bear = game.Place(game.Alice, "Grizzly Bears");
        var expectedObject = siege.Ref;
        using (game.Game.EnterScope())
        {
            await game.Services.Zones.MoveCardsToAsync(
                [new(bear, ZoneType.Exile), new(siege, ZoneType.Graveyard)],
                ResolutionContext.For(game.Alice, null, game.Context(), chosenTargets: null));
            game.Script(game.Alice).QueueTargets([game.Bob]);
            await game.Services.Triggers.PutPendingTriggersOnStackAsync(game.Alice,
                game.Players.ToDictionary(player => player, player => (IPlayerAgent)game.Script(player)), game.Context());
        }
        var live = Assert.IsType<TriggeredAbility>(game.Services.Stack.Top);
        live.SourceObject.Should().Be(expectedObject);
        var copy = SandboxGame.From(game.Players, new GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);
        copy.State.IsComplete.Should().BeTrue();
        var restored = Assert.IsType<TriggeredAbility>(copy.Game.Services.Stack.Top);
        restored.SourceObject.Should().Be(expectedObject);
        restored.Id.Should().Be(live.Id);
        restored.Source.Should().NotBeSameAs(live.Source);
        var opponent = copy.Game.Players.Single(player => player.Id == game.Bob.Id);
        using (copy.UncheckedDriver.Open()) await copy.UncheckedDriver.PriorityRoundAsync();
        opponent.LifeTotal.Should().Be(game.Bob.LifeTotal - 1);
        await game.ResolveAsync();
        game.Bob.LifeTotal.Should().Be(opponent.LifeTotal);
    }
}
