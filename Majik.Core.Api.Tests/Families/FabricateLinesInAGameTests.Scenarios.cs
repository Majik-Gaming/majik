using System.Threading.Channels;
using FluentAssertions;
using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Layers;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class FabricateLinesInAGameTests
{
    [Fact]
    public async Task OtherLineGamesCanResolveLaterEntryChoicesWithoutAQueue()
    {
        using var game = CombatKeywordLinesInAGameTests.NewGame(Variant.ThreeSeats);
        var first = (Permanent)game.Enter(game.Carol, Augmenter);
        await game.ResolveAsync();
        var later = (Permanent)game.Enter(game.Bob, "Glint-Sleeve Artisan");
        await game.ResolveAsync();

        Servos(game.Carol).Should().HaveCount(2);
        Servos(game.Bob).Should().ContainSingle();
        first.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(0);
        later.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(0);

        game.Script(game.Bob).QueueYesNo(true);
        var scripted = (Permanent)game.Enter(game.Bob, Augmenter);
        await game.ResolveAsync();
        scripted.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(2);
        Servos(game.Bob).Should().ContainSingle();
    }

    [Fact]
    public async Task OtherLineGamesStillNeedAnAnswerForAnyOtherOptionalEntryTrigger()
    {
        using var game = CombatKeywordLinesInAGameTests.NewGame();
        game.Enter(game.Alice, "Borderland Ranger");
        var resolve = () => game.ResolveAsync();
        await resolve.Should().ThrowAsync<InvalidOperationException>().WithMessage("*no response was queued*");
    }

    /// <summary>CR 614.16, 701.7a: whichever half is chosen is doubled, and only that half.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DoublingSeasonDoublesTheChosenHalf(bool counters)
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Doubling Season");
        game.Script(game.Alice).QueueYesNo(counters);
        var bearer = (Permanent)game.Enter(game.Alice, Augmenter);
        var placements = game.Record<CounterAddedEvent>();
        var moves = game.Record<CardMovedEvent>();
        await game.ResolveAsync();

        game.Script(game.Alice).YesNoAsked.Should().ContainSingle();
        placements.Select(placement => placement.Amount).Should().Equal(counters ? [4] : Array.Empty<int>());
        bearer.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(counters ? 4 : 0);
        AssertServos(moves, game.Alice, counters ? 0 : 4);
    }

    [Fact]
    public async Task CounteredTriggerGivesNeitherBenefit()
    {
        using var game = new TestGame();
        var bearer = (Permanent)game.Enter(game.Alice, Augmenter);
        await StackPending(game);
        await ScenarioKit.Cast(game, game.Bob, "Tale's End", "1U", game.Services.Stack.Top!);
        await game.ResolveAsync();
        bearer.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(0);
        game.Script(game.Alice).YesNoAsked.Should().BeEmpty();
        Servos(game.Alice).Should().BeEmpty();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LosingAbilitiesSuppressesEntryButDoesNotRemoveAStackedTrigger(bool stacked)
    {
        using var game = new TestGame(bob: new TestSeat(Deck: ["Island", "Island"]));
        Permanent bearer;
        if (stacked)
        {
            bearer = (Permanent)game.Enter(game.Alice, Augmenter);
            await StackPending(game);
            await ScenarioKit.Cast(game, game.Bob, "Dress Down", "1U");
        }
        else
        {
            game.Enter(game.Bob, "Dress Down");
            await game.ResolveAsync();
            bearer = (Permanent)game.Enter(game.Alice, Augmenter);
        }
        if (stacked) game.Script(game.Alice).QueueYesNo(true);
        await game.ResolveAsync();
        bearer.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(stacked ? 2 : 0);
        game.Script(game.Alice).YesNoAsked.Should().HaveCount(stacked ? 1 : 0);
    }

    [Fact]
    public async Task ASourceThatStopsBeingACreatureCanStillReceiveCounters()
    {
        using var game = new TestGame();
        var source = (Permanent)game.Enter(game.Alice, "Accomplished Automaton");
        game.Script(game.Alice).QueueYesNo(true);
        AtPriority(game, () => game.Services.Effects.Register(TypeEffects.NotACreature(source)));
        await game.ResolveAsync();
        CurrentCharacteristics.HasType(source, CardType.Creature).Should().BeFalse();
        source.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(1);
        game.Script(game.Alice).YesNoAsked.Should().ContainSingle();
    }

    [Fact]
    public async Task ADepartingControllerLosesTheTriggerEvenIfTheBearerStays()
    {
        using var game = new TestGame(carol: new TestSeat());
        var bearer = (Permanent)game.Place(game.Bob, Augmenter, ZoneType.Hand);
        game.Services.Zones.MoveCard(bearer, ZoneType.Hand, ZoneType.Battlefield, game.Alice);
        await StackPending(game);
        bearer.ChangeController(game.Bob);
        _ = game.Game.ConcedeWhenNextChecked(game.Alice);
        await game.ResolveAsync();
        game.Alice.HasLost.Should().BeTrue();
        bearer.Zone.Should().Be(ZoneType.Battlefield);
        bearer.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(0);
        game.Script(game.Alice).YesNoAsked.Should().BeEmpty();
        Servos(game.Bob).Should().BeEmpty();
    }

    [Fact]
    public async Task SimultaneousEntriesResolveInReverseApnapOrder()
    {
        using var game = new TestGame(carol: new TestSeat());
        var entries = game.Players.Select(p =>
            new ZoneService.NewEntry((Permanent)game.Game.CreateCard(p, Augmenter), p)).ToArray();
        foreach (var player in game.Players) game.Script(player).QueueYesNo(false);
        var moves = game.Record<CardMovedEvent>();
        var context = new ResolutionContext(game.Alice, null, game.Context(), []);
        await game.Services.Zones.PutNewObjectsOntoBattlefieldAsync(entries, context, false, null, static _ => { });
        await game.ResolveAsync();

        moves.Where(e => e.Card is Permanent { IsToken: true }).Select(e => e.Card.Controller)
            .Should().Equal(game.Carol, game.Carol, game.Bob, game.Bob, game.Alice, game.Alice);
        game.Players.Should().OnlyContain(p => game.Script(p).YesNoAsked.Count == 1);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task TheBotTakesCountersOnlyOnItsOwnEligibleBearer(bool stolen, bool prohibited)
    {
        using var game = new TestGame(carol: new TestSeat());
        if (prohibited) game.Place(game.Bob, "Solemnity");
        var bearer = (Permanent)game.Enter(game.Alice, Augmenter);
        await StackPending(game);
        if (stolen) bearer.ChangeController(game.Carol);
        game.SetAgent(game.Alice, new BotPlayerAgent(game.Alice, new BotConfig("Burn", Strategy: "heuristic", RandomSeed: 1)));

        await game.ResolveAsync();

        var counters = !stolen && !prohibited;
        bearer.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(counters ? 2 : 0);
        Servos(game.Alice).Should().HaveCount(counters ? 0 : 2);
        Servos(game.Carol).Should().BeEmpty();
    }

    [Theory]
    [InlineData(Augmenter)]
    [InlineData(Edgecrafters)]
    public async Task TokenCopiesOfEitherBuildRouteGetTheirOwnFabricate(string name)
    {
        using var game = new TestGame();
        var original = (Permanent)game.Place(game.Bob, name);
        game.Script(game.Alice).QueueYesNo(true);
        await ScenarioKit.Cast(game, game.Alice, "Rite of Replication", "2UU", original);
        await game.ResolveAsync();

        var copy = game.Alice.Zones.Battlefield.CardsView.OfType<Permanent>()
            .Should().ContainSingle(card => card.IsToken && card.Name == name).Which;
        copy.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(2);
        original.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(0);
        game.Script(game.Alice).YesNoAsked.Should().ContainSingle();
        game.Script(game.Bob).YesNoAsked.Should().BeEmpty();
    }

    [Fact]
    public async Task ForkOfAStackedFabricateKeepsTheSameInstanceAndCanChooseDifferently()
    {
        using var game = new TestGame();
        var bearer = (Permanent)game.Enter(game.Alice, Augmenter);
        await StackPending(game);
        var fork = SandboxGame.From(game.Players, new GameRandom(89), player =>
        {
            var script = new ScriptedAgent { PlainAnswers = true };
            script.QueueYesNo(false);
            return script;
        }, game.Services.Stack, game.Context().TurnState, game.Services.Cards);
        fork.State.IsComplete.Should().BeTrue();
        var forkAlice = fork.State.PlayerFor(game.Alice);
        var forkBearer = (Permanent)fork.State.CopyOf(bearer);
        var liveTrigger = Assert.IsType<TriggeredAbility>(game.Services.Stack.Top);
        var forkTrigger = Assert.IsType<TriggeredAbility>(fork.Game.Services.Stack.Top);
        (forkTrigger.SourceObject, forkTrigger.KeywordValue).Should().Be((liveTrigger.SourceObject, 2));

        using (fork.Driver.Open())
        {
            fork.Driver.SetPosition(forkAlice, 1, StepStateType.PreCombatMain);
            await fork.Driver.PriorityRoundAsync();
        }
        game.Script(game.Alice).QueueYesNo(true);
        await game.ResolveAsync();

        forkBearer.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(0);
        Servos(forkAlice).Should().HaveCount(2);
        bearer.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(2);
        Servos(game.Alice).Should().BeEmpty();
    }

    [Fact]
    public async Task SavingAtFabricateRestoresTheChoiceAndReplaysTheReplacement()
    {
        static GameFacade Position()
        {
            var table = LiveTable.Create(new Seat(Hand: [Augmenter], Battlefield: ["Plains", "Plains", "Wastes", "Wastes"]),
                new Seat());
            table.Facade.Game.Services.Replacements.Register(new LambdaReplacement<TokenCreationIntent>(
                (_, _) => true, (_, _) => throw new InvalidOperationException("Fabricate must await the replacement."),
                async (intent, _, context) =>
                {
                    var doubleBatch = await Decisions.EffectQuestions.MayAsync(context.Decisions, intent.Controller,
                        context.Game, "Double the batch?", BotIntent.Token, null, context.Ct);
                    return doubleBatch ? intent with { Count = intent.Count * 2 } : intent;
                }, oneShot: true));
            return table.Facade;
        }

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(89));
        using var live = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        await live.StartFullGameAsync(firstPlayerSlot: 0, rng: new GameRandom(89)).WaitAsync(HangGuard.Bound);
        var bearer = live.Alice.Zones.Hand.CardsView.Single(card => card.Name == Augmenter);
        PromptDto? pending = null;
        for (var i = 0; i < 64; i++)
        {
            var next = prompts.Reader.ReadAsync().AsTask();
            var completed = await Task.WhenAny(next, live.FullGameTask!).WaitAsync(HangGuard.Bound);
            completed.Should().BeSameAs(next, "the game must offer Fabricate before ending");
            var prompt = await next;
            if (prompt.YesNoView is { } yesNo)
            {
                yesNo.Question.Should().Contain("2 +1/+1").And.Contain("2 Servo");
                pending = prompt;
                break;
            }
            GameCommand answer = prompt.ExpectedKinds.Contains(nameof(MulliganCommand)) ? new MulliganCommand(true)
                : prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand)) ? new ChooseManaCommand([])
                : prompt.ChoiceView is { } choice ? new ChoiceCommand(choice.Kind,
                    (prompt.ChoiceOptions?.Select(option => option.Id)
                        ?? prompt.Candidates?.Select(card => card.InstanceId) ?? []).Take(choice.Min).ToArray())
                : prompt.LegalActions?.CastableCardIds.Contains(bearer.InstanceId) == true ? LiveTable.Cast(bearer)
                : new PassPriorityCommand();
            await live.SubmitAsync(answer with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        }

        pending.Should().NotBeNull("the game must offer exactly one Fabricate decision in the first main phase");
        var saved = live.SaveSnapshot();
        using var replay = await Restore(saved);
        using var fork = await Restore(saved);
        await Reply(live, false);
        await Reply(live, true);
        await Reply(replay, false);
        await Reply(replay, true);
        await Reply(fork, true);

        var tokenIds = Servos(live.Alice).Select(token => token.InstanceId).ToArray();
        tokenIds.Should().HaveCount(4);
        Servos(replay.Alice).Select(token => token.InstanceId).Should().Equal(tokenIds);
        StateFingerprint.Of(replay.Seats, replay.LiveStack, replay.Triggers.PendingCount, includeStackIdentity: true)
            .Should().Be(StateFingerprint.Of(live.Seats, live.LiveStack, live.Triggers.PendingCount, includeStackIdentity: true));
        Servos(fork.Alice).Should().BeEmpty();
        fork.Alice.Zones.Battlefield.CardsView.OfType<Permanent>().Single(card => card.Name == Augmenter)
            .Counters.Count(CounterType.PlusOnePlusOne).Should().Be(2);

        static async Task<GameFacade> Restore(GameSnapshot saved)
        {
            using var restoredIds = DeterministicIdScope.Push(new DeterministicIdSource(89));
            return await GameFacade.FromSnapshot(saved, Position).WaitAsync(HangGuard.Bound);
        }

        static async Task Reply(GameFacade game, bool choice)
        {
            game.RemoteAgentOf(game.Alice.Id).ExpectedCommandKinds.Should().Contain(typeof(ChooseYesNoCommand));
            await game.SubmitAsync(new ChooseYesNoCommand(choice) { PlayerId = game.Alice.Id }).WaitAsync(HangGuard.Bound);
        }
    }

    private static Task<bool> StackPending(TestGame game) => game.Services.Triggers.PutPendingTriggersOnStackAsync(
        game.Alice, game.Players.ToDictionary(player => player, player => (IPlayerAgent)game.Script(player)), game.Context());
}
