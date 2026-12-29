using System.Threading.Channels;
using FluentAssertions;
using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.Stack;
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

    [Fact]
    public async Task TheStackedReturnReplaysFromAClientSave()
    {
        static (LiveTable Table, Permanent Borrowed) Position()
        {
            var table = LiveTable.Create(
                new Seat(Hand: ["Badgermole Cub"], Battlefield: ["Forest", "Forest"]),
                new Seat(Hand: ["Lightning Bolt"], Battlefield: ["Forest", "Mountain"]));
            var borrowed = (Permanent)table.In(table.Bob, ZoneType.Battlefield, "Forest");
            table.Facade.Game.Services.Effects.Register(ControlEffects.Gain(borrowed, table.Alice));
            table.PreferTargets.Add(borrowed.InstanceId);
            return (table, borrowed);
        }

        var (live, borrowed) = Position();
        using var facade = live.Facade;
        var cub = live.In(live.Alice, ZoneType.Hand, "Badgermole Cub");
        var bolt = live.In(live.Bob, ZoneType.Hand, "Lightning Bolt");
        GameSnapshot? saved = null;
        await live.RunAsync(Command, Command);

        GameCommand? Command(PromptDto prompt)
        {
            if (facade.LiveStack.Top is DelayedTriggeredAbility) saved ??= facade.SaveSnapshot();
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
        replay.LiveStack.Top.Should().BeOfType<DelayedTriggeredAbility>();
        var current = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
        while (prompts.Reader.TryRead(out var later)) current = later;
        while (replay.LiveStack.Count != 0)
        {
            await replay.SubmitAsync(new PassPriorityCommand { PlayerId = current.PlayerId }).WaitAsync(HangGuard.Bound);
            current = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
        }
        var returned = replay.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Single(card => card.Owner == replay.Bob);
        returned.Name.Should().Be(borrowed.Name);
        returned.Ref.Incarnation.Should().Be(borrowed.Ref.Incarnation);
        returned.IsTapped.Should().BeTrue();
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

    private static async Task BendWithCub(TestGame game, Permanent land)
    {
        game.Script(game.Alice).QueueTargets([land]);
        var cub = game.Enter(game.Alice, "Badgermole Cub");
        await game.ResolveAsync();
        land.IsEffectivelyCreature().Should().BeTrue();
        game.Leave(cub, ZoneType.Graveyard);
    }
}
