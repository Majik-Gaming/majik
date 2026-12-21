using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Rules;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed partial class SkylineDespotInAGameTests
{
    private const string Despot = "Skyline Despot";
    private const string Family = "line." + TriggeredLineFamily.FamilyName;
    private const string Entry = EntryBecomeMonarchPartition.Name;
    private const string Upkeep = MonarchUpkeepDragonPartition.Name;
    private static readonly TriggeredCreatureToken Dragon = new(5, 5, ManaColor.Red, CardSubtype.Dragon, Flying: true);

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheDeckBuiltDespotTakesTheCrownAndMakesThePrintedDragonInCommander(int seats)
    {
        CardPlayability.RefusedIn([Despot], EmbeddedCardRepository.Shared, seats).Should().BeEmpty();
        var seat = new TestSeat(Deck: [Despot, .. Enumerable.Repeat("Mountain", 98)], Commanders: ["Dragonlord Atarka"]);
        using var game = new TestGame(seat, seat, seats == 4 ? seat : null, dave: seats == 4 ? seat : null,
            format: GameFormat.Commander, playersGame: true);
        var you = game.Players[^1];
        game.SetTurn(you);
        Assert.True(game.Game.BecomeMonarch(game.Alice));
        var source = (Permanent)you.Zones.Library.CardsView.Single(card => card.Name == Despot);
        game.Services.Zones.MoveCard(source, ZoneType.Library, ZoneType.Hand);
        game.AddMana(you, "5RR");
        await VerifyEntry(game, you, async () => Assert.True(await game.CastAsync(you, source)));

        source.Zone.Should().Be(ZoneType.Battlefield);
        source.HasEffectiveKeyword("Flying").Should().BeTrue();
        source.Abilities.OfType<TriggeredAbility>().Should().HaveCount(2);
        await VerifyUpkeep(game, you, source);
        Dragons(game.Alice, 0);
    }

    [Fact]
    [ProvesFamily(Family, Scenario.ControlChange, Partition = Entry)]
    [ProvesFamily(Family, Scenario.ThreeSeats, Partition = Entry)]
    [ProvesFamily(Family, Scenario.ControlChange, Partition = Upkeep)]
    [ProvesFamily(Family, Scenario.ThreeSeats, Partition = Upkeep)]
    public async Task TheThirdSeatKeepsItsFiringsThroughTwoChangesInControl()
    {
        using var game = new TestGame(carol: new());
        var source = (Permanent)game.Place(game.Alice, Despot, ZoneType.Hand);
        Assert.True(game.Game.BecomeMonarch(game.Bob));
        await game.Services.Zones.MoveCardAsync(source, ZoneType.Hand, ZoneType.Battlefield,
            new ResolutionContext(game.Carol, null, game.Context(game.Carol), []), game.Carol);
        Assert.Same(game.Alice, source.Owner);
        var entry = StackFiring(game, game.Carol, source);
        source.ChangeController(game.Alice);
        Assert.Same(game.Carol, entry.ControllerWhenTriggered);
        await game.ResolveAsync();
        Assert.Same(game.Carol, game.Game.Monarch);

        source.ChangeController(game.Carol);
        game.Script(game.Carol).QueuePriorityAt(StepStateType.Upkeep, _ =>
        {
            var upkeep = Assert.IsType<TriggeredAbility>(game.Services.Stack.Top);
            Assert.Same(game.Carol, upkeep.ControllerWhenTriggered);
            source.ChangeController(game.Bob);
            return PriorityAction.Pass;
        });
        await VerifyUpkeep(game, game.Carol, source);
        Assert.Same(game.Bob, source.Controller);
        Dragons(game.Alice, 0);
        Dragons(game.Bob, 0);
    }

    [Fact]
    public async Task AnotherSeatsUpkeepAndACrownGainedAfterTheTriggerPointMakeNoDragon()
    {
        using var game = new TestGame(carol: new());
        game.Place(game.Alice, Despot);
        Assert.True(game.Game.BecomeMonarch(game.Alice));
        await BeginUpkeep(game, game.Bob);
        Dragons(game.Alice, 0);

        Assert.True(game.Game.BecomeMonarch(game.Carol));
        game.Script(game.Alice).QueuePriorityAt(StepStateType.Upkeep, _ =>
        {
            game.Services.Stack.IsEmpty.Should().BeTrue();
            Assert.True(game.Game.BecomeMonarch(game.Alice));
            return PriorityAction.Pass;
        });
        await BeginUpkeep(game, game.Alice);
        Assert.Same(game.Alice, game.Game.Monarch);
        Dragons(game.Alice, 0);
    }

    [Fact]
    public async Task AnOpponentsBlinkTakesTheCrownBeforeTheUpkeepTriggerResolves()
    {
        using var game = new TestGame(carol: new());
        var source = (Permanent)game.Place(game.Alice, Despot);
        var rival = (Permanent)game.Place(game.Carol, Despot);
        var blink = game.Place(game.Carol, "Cloudshift", ZoneType.Hand);
        game.Place(game.Carol, "Plains");
        Assert.True(game.Game.BecomeMonarch(game.Alice));
        game.Script(game.Carol).QueuePriorityAt(StepStateType.Upkeep, _ =>
        {
            var firing = Assert.IsType<TriggeredAbility>(game.Services.Stack.Top);
            Assert.Same(source, firing.Source);
            Assert.Same(game.Alice, game.Game.Monarch);
            game.Script(game.Carol).QueueTargets([rival]);
            return new PriorityAction.CastSpell(blink, []);
        });

        await BeginUpkeep(game, game.Alice);
        blink.Zone.Should().Be(ZoneType.Graveyard);
        Assert.Same(game.Carol, game.Game.Monarch);
        Dragons(game.Alice, 0);
        Dragons(game.Carol, 0);
    }

    [Fact]
    [ProvesFamily(Family, Scenario.LastKnownInformation, Partition = Entry)]
    [ProvesFamily(Family, Scenario.LastKnownInformation, Partition = Upkeep)]
    public async Task BothFiringsSurviveTheirExactSourceLeaving()
    {
        using var game = new TestGame();
        Assert.True(game.Game.BecomeMonarch(game.Bob));
        await VerifyEntry(game, game.Alice, async () =>
        {
            var source = (Permanent)await game.EnterAsync(game.Alice, Despot);
            StackFiring(game, game.Alice, source);
            game.Leave(source, ZoneType.Exile);
        });

        var present = (Permanent)game.Place(game.Alice, Despot);
        var incarnation = present.Ref;
        game.Script(game.Alice).QueuePriorityAt(StepStateType.Upkeep, _ =>
        {
            var firing = Assert.IsType<TriggeredAbility>(game.Services.Stack.Top);
            Assert.Equal(incarnation, firing.SourceObject);
            game.Leave(present, ZoneType.Exile);
            return PriorityAction.Pass;
        });
        await VerifyUpkeep(game, game.Alice, present);
        present.Zone.Should().Be(ZoneType.Exile);
    }

    [Fact]
    [ProvesFamily(Family, Scenario.Copy, Partition = Entry)]
    [ProvesFamily(Family, Scenario.Copy, Partition = Upkeep)]
    public async Task ATokenCopyTakesTheCrownAndMakesItsOwnControllersDragon()
    {
        using var game = new TestGame(carol: new());
        var original = (Permanent)game.Place(game.Alice, Despot);
        Permanent? copy = null;
        Assert.True(game.Game.BecomeMonarch(game.Bob));
        await VerifyEntry(game, game.Carol, () =>
        {
            copy = Assert.Single(TokenFactory.CreateCopies(original, game.Carol, zones: game.Services.Zones));
            Assert.Equal(copy.Ref, Assert.IsType<TriggeredAbility>(Assert.Single(game.Services.Triggers.QueuedSince(0))).SourceObject);
            return Task.CompletedTask;
        });
        Assert.NotNull(copy);
        copy.IsToken.Should().BeTrue();
        await VerifyUpkeep(game, game.Carol, copy);
        Dragons(game.Alice, 0);
        Dragons(game.Bob, 0);
    }

    [Fact]
    public async Task AProhibitionStillPreventsTheResolvingEntryFromTakingTheCrown()
    {
        using var game = new TestGame();
        Assert.True(game.Game.BecomeMonarch(game.Bob));
        var source = (Permanent)await game.EnterAsync(game.Alice, Despot);
        StackFiring(game, game.Alice, source);
        game.Game.PreventBecomingMonarchThisTurn(game.Alice);
        var changes = game.Record<MonarchChangedEvent>();
        await game.ResolveAsync();
        Assert.Same(game.Bob, game.Game.Monarch);
        changes.Should().BeEmpty();
    }

    [Fact]
    [ProvesFamily(Family, Scenario.Replacement, Partition = Entry)]
    public async Task AReplacementThatDivertsTheEntryLeavesTheCrownWithItsHolder()
    {
        using var game = new TestGame();
        Assert.True(game.Game.BecomeMonarch(game.Bob));
        var source = (Permanent)game.Place(game.Alice, Despot, ZoneType.Hand);
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => move.Card == source && move.ToZone == ZoneType.Battlefield,
            (move, _) => move with { ToZone = ZoneType.Exile }, oneShot: true));

        await game.EnterAsync(game.Alice, source);
        source.Zone.Should().Be(ZoneType.Exile);
        game.Services.Triggers.PendingCount.Should().Be(0);
        Assert.Same(game.Bob, game.Game.Monarch);
    }

    [Fact]
    [ProvesFamily(Family, Scenario.Replacement, Partition = Upkeep)]
    public async Task ATokenReplacementDoublesTheDragonsWithTheirPrintedCharacteristics()
    {
        using var game = new TestGame(carol: new());
        var source = (Permanent)game.Place(game.Carol, Despot);
        await ScenarioKit.PutReplacement(game, game.Carol, "Doubling Season");
        Assert.True(game.Game.BecomeMonarch(game.Carol));
        await VerifyUpkeep(game, game.Carol, source, count: 2);
        Dragons(game.Alice, 0);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task BothFiringsKeepTheirSourceAndControllerInWaitingAndStackedNestedForks(bool upkeep, bool stacked)
    {
        using var live = new TestGame(carol: new(), dave: new());
        var you = live.Players[^1];
        live.SetTurn(you, StepStateType.Upkeep);
        Assert.True(live.Game.BecomeMonarch(upkeep ? you : live.Carol));
        var source = (Permanent)(upkeep ? live.Place(you, Despot) : await live.EnterAsync(you, Despot));
        if (upkeep) live.Services.EventBus.Publish(new StepStartedEvent(StepStateType.Upkeep, you));
        if (stacked) StackFiring(live, you, source);
        var original = CurrentFiring(live.Game, stacked);

        var first = Fork(live.Game);
        var child = Fork(first.Game);
        var childController = child.Game.Players[^1];
        var firing = CurrentFiring(child.Game, stacked);
        Assert.True(first.State.IsComplete);
        Assert.True(child.State.IsComplete);
        Assert.Same(childController, firing.ControllerWhenTriggered);
        Assert.Same(child.State.CardMap[source.InstanceId], firing.Source);
        Assert.Equal((original.Id, original.SourceObject), (firing.Id, firing.SourceObject));
        firing.TargetRequests.Should().BeEmpty();
        firing.ModeRequest.Should().BeNull();

        using (child.UncheckedDriver.Open()) await child.UncheckedDriver.PriorityRoundAsync();
        Assert.Same(childController, child.Game.Monarch);
        Dragons(childController, upkeep ? 1 : 0);
        Dragons(you, 0);
        Dragons(first.Game.Players[^1], 0);
        Assert.Same(upkeep ? you : live.Carol, live.Game.Monarch);

        if (!upkeep) return;
        using (first.UncheckedDriver.Open())
        {
            Assert.True(first.Game.BecomeMonarch(first.Game.Players[1]));
            await first.UncheckedDriver.PriorityRoundAsync();
        }
        Dragons(first.Game.Players[^1], 0);
        Dragons(childController, 1);
    }

    private static async Task VerifyEntry(TestGame game, Player you, Func<Task> enter)
    {
        var previous = game.Game.Monarch;
        var changes = game.Record<MonarchChangedEvent>();
        await enter();
        await game.ResolveAsync();
        Assert.Same(you, game.Game.Monarch);
        var change = Assert.Single(changes);
        Assert.Same(previous, change.PreviousMonarch);
        Assert.Same(you, change.NewMonarch);
    }

    private static async Task VerifyUpkeep(TestGame game, Player you, Permanent source, int count = 1)
    {
        var announced = new List<(object Source, Player? Controller)>();
        game.Services.EventBus.Subscribe<StackObjectAddedEvent>(added =>
        {
            var firing = Assert.IsType<TriggeredAbility>(added.StackObject);
            announced.Add((firing.Source, firing.ControllerWhenTriggered));
        });
        await BeginUpkeep(game, you);
        var firing = Assert.Single(announced);
        Assert.Same(source, firing.Source);
        Assert.Same(you, firing.Controller);
        Dragons(you, count);
    }

    private static Task BeginUpkeep(TestGame game, Player active)
    {
        game.SetTurn(active, StepStateType.Untap);
        return game.BeginStepAsync(StepStateType.Upkeep);
    }

    private static TriggeredAbility StackFiring(TestGame game, Player player, Permanent source)
    {
        var firing = CurrentFiring(game.Game, stacked: false);
        Assert.Equal(source.Ref, firing.SourceObject);
        Assert.Same(player, firing.ControllerWhenTriggered);
        game.Services.Triggers.PutPendingTriggersOnStack(player);
        Assert.Same(firing, game.Services.Stack.Top);
        return firing;
    }

    private static TriggeredAbility CurrentFiring(Majik.Core.Game.Game game, bool stacked) =>
        Assert.IsType<TriggeredAbility>(stacked ? game.Services.Stack.Top : Assert.Single(game.Services.Triggers.WaitingOrDelayed));

    private static SandboxGame Fork(Majik.Core.Game.Game game) => SandboxGame.From(game.Players, new GameRandom(724),
        _ => new ScriptedAgent { PlainAnswers = true }, game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);

    private static void Dragons(Player controller, int count) =>
        Dragon.Compare(controller, controller.Zones.Battlefield.CardsView.OfType<Permanent>()
            .Where(card => card.IsToken && card.Name != Despot), count);
}
