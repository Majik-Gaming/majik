using System.Threading.Channels;
using FluentAssertions;
using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.CardData.Factories;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Keywords;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.Stack;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

public class EarthbendReturnInAGameTests
{
    [Theory]
    [InlineData(ZoneType.Graveyard, false)]
    [InlineData(ZoneType.Exile, false)]
    [InlineData(ZoneType.Graveyard, true)]
    public async Task CubsEarthbendReturnsABorrowedLandToTheAbilityController(ZoneType destination, bool stolenAgain)
    {
        using var game = new TestGame(carol: stolenAgain ? new() : null, dave: stolenAgain ? new() : null);
        var land = (Permanent)game.Place(game.Bob, "Forest");
        game.Services.Effects.Register(ControlEffects.Gain(land, game.Alice));
        await BendWithCub(game, land);
        if (stolenAgain) game.Services.Effects.Register(ControlEffects.Gain(land, game.Carol));

        game.Leave(land, destination);
        await game.ResolveAsync();

        land.Zone.Should().Be(ZoneType.Battlefield);
        land.Controller.Should().BeSameAs(game.Alice);
        land.Owner.Should().BeSameAs(game.Bob);
        land.IsTapped.Should().BeTrue();
        land.IsEffectivelyCreature().Should().BeFalse();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AReturnDoesNotFollowTheCardThroughAnotherMove(bool returnedToTheSameZone)
    {
        using var game = new TestGame();
        var land = (Permanent)game.Place(game.Alice, "Forest");
        await BendWithCub(game, land);
        game.Leave(land, ZoneType.Graveyard);
        if (returnedToTheSameZone)
        {
            game.Services.Zones.MoveCard(land, ZoneType.Graveyard, ZoneType.Exile);
            game.Services.Zones.MoveCard(land, ZoneType.Exile, ZoneType.Graveyard);
        }
        else
        {
            game.Services.Zones.MoveCard(land, ZoneType.Graveyard, ZoneType.Battlefield, game.Alice);
            game.Leave(land, ZoneType.Graveyard);
        }
        await game.ResolveAsync();
        land.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Fact]
    public async Task ACopiedReturnUsesItsOwnController()
    {
        using var game = new TestGame(carol: new(), dave: new());
        var land = (Permanent)game.Place(game.Bob, "Forest");
        game.Services.Effects.Register(ControlEffects.Gain(land, game.Alice));
        await BendWithCub(game, land);
        game.Leave(land, ZoneType.Graveyard);

        using (game.Game.EnterScope())
        {
            game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
            var entry = game.Services.Stack.TargetableEntries().OfType<StackEntry>().Single();
            entry.Object.Should().BeOfType<DelayedTriggeredAbility>().Which.Source
                .Should().BeOfType<Creature>().Which.Name.Should().Be("Badgermole Cub");
            OntoTheStack.CopyDelayed(game.Services.Stack, entry, game.Carol, game.Services.EventBus);
        }
        await game.ResolveAsync();
        land.Controller.Should().BeSameAs(game.Carol);
        land.Owner.Should().BeSameAs(game.Bob);
        land.IsTapped.Should().BeTrue();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task APlayerLeavingCannotBringBackTheLand(bool abilityControllerLeaves)
    {
        using var game = new TestGame(carol: new(), dave: new());
        var land = (Permanent)game.Place(game.Bob, "Forest");
        game.Services.Effects.Register(ControlEffects.Gain(land, game.Alice));
        await BendWithCub(game, land);
        game.Game.Leave(abilityControllerLeaves ? game.Alice : game.Bob, LeaveReason.Conceded);
        if (abilityControllerLeaves) game.Leave(land, ZoneType.Graveyard);
        await game.ResolveAsync();

        if (abilityControllerLeaves) land.Zone.Should().Be(ZoneType.Graveyard);
        else land.HasLeftTheGame.Should().BeTrue();
    }

    [Fact]
    public async Task PhasingAndSimultaneousDeathsKeepTheTwoLandsSeparate()
    {
        using var game = new TestGame(carol: new(), dave: new());
        var first = (Permanent)game.Place(game.Alice, "Forest");
        var second = (Permanent)game.Place(game.Alice, "Forest");
        await BendWithCub(game, first);
        await BendWithCub(game, second);
        await BendWithCub(game, second);

        PhaseGroups.Apply([first], []);
        game.Services.Triggers.PendingCount.Should().Be(0);
        PhaseGroups.Apply([], [first]);
        using (game.Game.EnterScope())
            await game.Services.Zones.MoveCardsReportingAsync(
                [new ZoneMove(first, ZoneType.Graveyard), new ZoneMove(second, ZoneType.Graveyard)],
                ResolutionContext.For(game.Alice, game.Script(game.Alice), game.Context(), chosenTargets: null));

        game.Services.Triggers.PendingCount.Should().Be(3);
        await game.ResolveAsync();
        first.IsPresentOnBattlefield.Should().BeTrue();
        second.IsPresentOnBattlefield.Should().BeTrue();
        (first.IsTapped && second.IsTapped).Should().BeTrue();
    }

    [Fact]
    public async Task AnEntryProhibitionLeavesTheCardInItsGraveyard()
    {
        using var game = new TestGame();
        var land = (Permanent)game.Place(game.Alice, "Dryad Arbor");
        game.Place(game.Bob, "Grafdigger's Cage");
        await BendWithCub(game, land);
        game.Leave(land, ZoneType.Graveyard);
        await game.ResolveAsync();
        land.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheGameForkKeepsTheDelayedReturn(bool alreadyTriggered)
    {
        using var game = new TestGame();
        var land = (Permanent)game.Place(game.Bob, "Forest");
        game.Services.Effects.Register(ControlEffects.Gain(land, game.Alice));
        await BendWithCub(game, land);
        if (alreadyTriggered) game.Leave(land, ZoneType.Graveyard);

        var fork = SandboxGame.From(game.Players, new GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true },
            liveStack: game.Services.Stack, liveTurnState: game.Services.TurnState, cardRepo: EmbeddedCardRepository.Shared);
        var copy = (Permanent)fork.Game.TryGet(land.Ref)!;
        using (fork.Driver.Open())
        {
            if (!alreadyTriggered) fork.Game.Services.Zones.MoveCard(copy, ZoneType.Battlefield, ZoneType.Graveyard);
            await fork.Driver.PriorityRoundAsync();
        }

        fork.State.StackCopyIssues.Should().BeEmpty();
        copy.IsPresentOnBattlefield.Should().BeTrue();
        copy.Controller!.Id.Should().Be(game.Alice.Id);
        copy.IsTapped.Should().BeTrue();
        land.Zone.Should().Be(alreadyTriggered ? ZoneType.Graveyard : ZoneType.Battlefield);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheReturnReplaysFromAClientSave(bool atReplacementChoice)
    {
        var name = atReplacementChoice ? "Breeding Pool" : "Forest";
        (LiveTable Table, Permanent Borrowed) Position()
        {
            var table = LiveTable.Create(
                new Seat(Hand: ["Badgermole Cub"], Battlefield: ["Forest", "Forest"]),
                new Seat(Hand: ["Lightning Bolt"], Battlefield: [name, "Mountain"]));
            var borrowed = (Permanent)table.In(table.Bob, ZoneType.Battlefield, name);
            table.Facade.Game.Services.Effects.Register(ControlEffects.Gain(borrowed, table.Alice));
            table.PreferTargets.Add(borrowed.InstanceId);
            return (table, borrowed);
        }

        var (live, borrowed) = Position();
        using var facade = live.Facade;
        var cub = live.In(live.Alice, ZoneType.Hand, "Badgermole Cub");
        var bolt = live.In(live.Bob, ZoneType.Hand, "Lightning Bolt");
        GameSnapshot? saved = null;
        live.YesNoAnswer = false;
        using var capture = facade.SubscribePrompts(prompt =>
        {
            if (atReplacementChoice && facade.LiveStack.CurrentlyResolving is DelayedTriggeredAbility
                && prompt.ExpectedKinds.Contains(nameof(ChooseYesNoCommand)))
                saved ??= facade.SaveSnapshot();
        });
        await live.RunAsync(Command, Command);

        GameCommand? Command(PromptDto prompt)
        {
            if (!atReplacementChoice && facade.LiveStack.Top is DelayedTriggeredAbility)
                saved ??= facade.SaveSnapshot();
            var legal = prompt.LegalActions?.CastableCardIds;
            if (legal?.Contains(cub.InstanceId) == true) return LiveTable.Cast(cub);
            if (borrowed.IsEffectivelyCreature() && legal?.Contains(bolt.InstanceId) == true) return LiveTable.Cast(bolt);
            return null;
        }
        live.Problems.Should().BeEmpty();
        borrowed.Controller.Should().BeSameAs(live.Alice);
        borrowed.IsTapped.Should().BeTrue();

        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(Assert.IsType<GameSnapshot>(saved), () => Position().Table.Facade,
            f => f.SubscribePrompts(p => prompts.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
        var current = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
        while (prompts.Reader.TryRead(out var later)) current = later;
        if (atReplacementChoice)
        {
            replay.LiveStack.CurrentlyResolving.Should().BeOfType<DelayedTriggeredAbility>();
            current.ExpectedKinds.Should().Contain(nameof(ChooseYesNoCommand));
            await replay.SubmitAsync(new ChooseYesNoCommand(true) { PlayerId = current.PlayerId }).WaitAsync(HangGuard.Bound);
            current = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
        }
        else replay.LiveStack.Top.Should().BeOfType<DelayedTriggeredAbility>();
        while (replay.LiveStack.Count != 0)
        {
            await replay.SubmitAsync(new PassPriorityCommand { PlayerId = current.PlayerId }).WaitAsync(HangGuard.Bound);
            current = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
        }
        var returned = replay.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Single(card => card.Owner == replay.Bob);
        returned.Name.Should().Be(borrowed.Name);
        returned.Ref.Incarnation.Should().Be(borrowed.Ref.Incarnation);
        returned.IsTapped.Should().BeTrue();
        replay.Alice.LifeTotal.Should().Be(live.Alice.LifeTotal - (atReplacementChoice ? 2 : 0));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothBotsEarthbendTheOnlyLandTheyControl(bool clientBot)
    {
        using var game = new TestGame();
        var land = (Permanent)game.Place(game.Bob, "Forest");
        game.Place(game.Bob, "Forest");
        game.Services.Effects.Register(ControlEffects.Gain(land, game.Alice));
        game.SetAgent(game.Alice, clientBot
            ? new BotPlayerAgent(game.Alice, new BotConfig("Default", Strategy: "heuristic", RandomSeed: 1))
            : new HeuristicBotAgent());
        game.Enter(game.Alice, "Badgermole Cub");
        await game.ResolveAsync();
        land.IsEffectivelyCreature().Should().BeTrue();

        game.Leave(land, ZoneType.Exile);
        await game.ResolveAsync();
        land.Controller.Should().BeSameAs(game.Alice);
        land.IsTapped.Should().BeTrue();
    }

    [Fact]
    public async Task AReplacementCanMakeTheEarthbentLandReturnUntapped()
    {
        using var game = new TestGame();
        var land = (Permanent)game.Place(game.Alice, "Forest");
        game.Place(game.Alice, "Spelunking");
        await BendWithCub(game, land);
        game.Leave(land, ZoneType.Graveyard);
        await game.ResolveAsync();
        land.IsPresentOnBattlefield.Should().BeTrue();
        land.IsTapped.Should().BeFalse();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheNewControllerGetsTheShockLandChoice(bool spelunking)
    {
        using var game = new TestGame();
        var land = (Permanent)game.Place(game.Bob, "Breeding Pool");
        if (spelunking) game.Place(game.Alice, "Spelunking");
        game.Services.Effects.Register(ControlEffects.Gain(land, game.Alice));
        await BendWithCub(game, land);
        game.Leave(land, ZoneType.Exile);
        game.Script(game.Alice).QueueYesNo(true);
        await game.ResolveAsync();

        land.Controller.Should().BeSameAs(game.Alice);
        land.IsTapped.Should().Be(!spelunking);
        (game.Alice.LifeTotal, game.Bob.LifeTotal).Should().Be((18, 20));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EarthbendPlayedInABotForkRegistersOnlyInThatGame(bool activateLand)
    {
        using var game = new TestGame();
        var land = (Permanent)game.Place(game.Alice, "Forest");
        var source = activateLand
            ? game.Place(game.Alice, "Ba Sing Se")
            : game.Place(game.Alice, "Badgermole Cub", ZoneType.Hand);
        game.AddMana(game.Alice, "2G");
        var script = new ScriptedAgent { PlainAnswers = true };
        var fork = ForkOf(game, seat => seat.Id == game.Alice.Id ? script : new ScriptedAgent { PlainAnswers = true });
        var you = fork.State.PlayerFor(game.Alice);
        var copiedLand = (Permanent)fork.Game.TryGet(land.Ref)!;
        var copiedSource = fork.Game.TryGet(source.Ref)!;
        var choose = activateLand
            ? (PriorityAction)new PriorityAction.ActivateAbility(
                copiedSource.Abilities.OfType<ActivatedAbility>().Single(ability => ability.TargetRequests.Count == 1), [])
            : new PriorityAction.CastSpell(copiedSource, []);
        script.QueueTargets([copiedLand]);

        using (fork.Driver.Open())
        {
            fork.Driver.SetPosition(you, 1, StepStateType.PreCombatMain);
            (await fork.Driver.ActAsync(you, choose)).Should().BeTrue();
            await fork.Driver.PriorityRoundAsync();
            copiedLand.IsEffectivelyCreature().Should().BeTrue();
            fork.Game.Services.Triggers.WaitingOrDelayed.OfType<DelayedTriggeredAbility>()
                .Should().ContainSingle().Which.Source.Should().BeSameAs(copiedSource);
            game.Services.Triggers.WaitingOrDelayed.Should().BeEmpty();
            fork.Game.Services.Zones.MoveCard(copiedLand, ZoneType.Battlefield, ZoneType.Graveyard);
            await fork.Driver.PriorityRoundAsync();
        }

        copiedLand.IsPresentOnBattlefield.Should().BeTrue();
        copiedLand.IsTapped.Should().BeTrue();
        land.IsEffectivelyCreature().Should().BeFalse();
        game.Services.Triggers.WaitingOrDelayed.Should().BeEmpty();
    }

    [Fact]
    public void EarthbendPrefersTheResolvingManagerOverTheSuppliedManager()
    {
        using var game = new TestGame();
        var land = (Permanent)game.Place(game.Alice, "Forest");
        var fork = ForkOf(game);
        var you = fork.State.PlayerFor(game.Alice);
        var copiedLand = (Permanent)fork.Game.TryGet(land.Ref)!;
        using (fork.Driver.Open())
        {
            var context = ResolutionContext.For(you, null, fork.Driver.ContextFor(you), chosenTargets: null);
            EarthbendAction.Apply(copiedLand, game.Alice, 1, game.Services.Effects, context, copiedLand, game.Services.Triggers);
        }

        fork.Game.Services.Triggers.WaitingOrDelayed.Should().ContainSingle().Which.Controller.Should().BeSameAs(you);
        game.Services.Triggers.WaitingOrDelayed.Should().BeEmpty();
        copiedLand.IsEffectivelyCreature().Should().BeTrue();
        land.IsEffectivelyCreature().Should().BeFalse();
    }

    [Theory]
    [InlineData(false, 21)]
    [InlineData(true, 20)]
    public async Task EntrySuppressionAppliesWhenEarthbendReturnsACreatureLand(bool suppress, int expectedLife)
    {
        using var game = new TestGame();
        var land = (Permanent)game.Place(game.Alice, "Dryad Arbor");
        await BendWithCub(game, land);
        game.Place(game.Alice, "Soul Warden");
        if (suppress)
            game.Enter(game.Bob, TorporOrbFactory.Create(game.Bob, game.Services.Triggers, game.Services.EventBus));

        game.Leave(land, ZoneType.Exile);
        await game.ResolveAsync();
        land.IsPresentOnBattlefield.Should().BeTrue();
        land.IsTapped.Should().BeTrue();
        game.Alice.LifeTotal.Should().Be(expectedLife);
    }

    [Fact]
    public async Task AForkAtTheReturnChoiceKeepsTheLastCommittedPosition()
    {
        using var game = new TestGame();
        var land = (Permanent)game.Place(game.Alice, "Breeding Pool");
        await BendWithCub(game, land);
        game.Leave(land, ZoneType.Graveyard);
        var agent = new WaitingForEntryChoice();
        game.SetAgent(game.Alice, agent);
        var resolving = game.ResolveAsync();
        try
        {
            var first = await Task.WhenAny(resolving, agent.Asked.Task).WaitAsync(HangGuard.Bound);
            first.Should().BeSameAs(agent.Asked.Task);
            var current = game.Services.Stack.CurrentlyResolving.Should().BeOfType<DelayedTriggeredAbility>().Subject;
            var copy = ForkOf(game);
            var copiedLand = (Permanent)copy.Game.TryGet(land.Ref)!;

            copiedLand.Zone.Should().Be(ZoneType.Graveyard);
            copy.State.PlayerFor(game.Alice).LifeTotal.Should().Be(20);
            copy.State.OccurrenceIssues.Should().ContainSingle().Which.Should().Be(
                new TriggerOccurrenceIssue(TriggerOccurrenceLocation.Resolving, 0, current.Id,
                    game.Services.Stack.CurrentlyResolvingEntryId, StackCopyReason.SuspendedOperation));
            Assert.Throws<IncompleteStackCopyException>(() => copy.Driver);

            agent.Answer.TrySetResult(true);
            await resolving.WaitAsync(HangGuard.Bound);
            land.IsPresentOnBattlefield.Should().BeTrue();
            land.IsTapped.Should().BeTrue();
            game.Alice.LifeTotal.Should().Be(18);
            copiedLand.Zone.Should().Be(ZoneType.Graveyard);
            copy.State.PlayerFor(game.Alice).LifeTotal.Should().Be(20);
        }
        finally
        {
            agent.Answer.TrySetResult(false);
        }
    }

    private static SandboxGame ForkOf(TestGame game, Func<Majik.Core.Players.Player, IPlayerAgent>? agents = null) =>
        SandboxGame.From(game.Players, new GameRandom(1), agents ?? (_ => new ScriptedAgent { PlainAnswers = true }),
            game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);

    private sealed class WaitingForEntryChoice : StubAgent, IPlayerAgent
    {
        internal TaskCompletionSource Asked { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource<bool> Answer { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<PriorityAction> ChoosePriorityActionAsync(GameContext ctx, CancellationToken ct) =>
            Task.FromResult(PriorityAction.Pass);

        public Task<bool> ChooseYesNoAsync(GameContext? ctx, string question, string? sourceCardName, CancellationToken ct)
        {
            Asked.TrySetResult();
            return Answer.Task.WaitAsync(ct);
        }
    }

    private static async Task BendWithCub(TestGame game, Permanent land)
    {
        game.Script(game.Alice).QueueTargets([land]);
        var cub = game.Enter(game.Alice, "Badgermole Cub");
        await game.ResolveAsync();
        land.IsEffectivelyCreature().Should().BeTrue();
        game.Leave(cub, ZoneType.Graveyard);
    }
}
