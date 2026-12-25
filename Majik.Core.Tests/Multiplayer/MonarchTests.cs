using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

/// <summary>CR 726.1, 726.3, 726.4. The designation in a running game.</summary>
public sealed class MonarchTests
{
    [Fact]
    public void OnlyAChangeOfHolderIsAnnounced()
    {
        using var table = new TestGame(carol: new());
        var game = table.Game;
        var changes = table.Record<MonarchChangedEvent>();
        var holdersSeen = new List<Player?>();
        table.Services.EventBus.Subscribe<MonarchChangedEvent>(_ => holdersSeen.Add(game.Monarch));

        Assert.Null(game.Monarch);
        Assert.True(game.BecomeMonarch(table.Carol));
        Assert.False(game.BecomeMonarch(table.Carol));
        Assert.True(game.BecomeMonarch(table.Bob));

        Assert.Same(table.Bob, game.Monarch);
        Assert.Equal(new (Player?, Player?)[] { (null, table.Carol), (table.Carol, table.Bob) },
            changes.Select(e => (e.PreviousMonarch, e.NewMonarch)));
        Assert.Equal(new[] { table.Carol, table.Bob }, holdersSeen);
    }

    [Fact]
    public async Task ARestrictionPreventsAcquisitionUntilCleanup()
    {
        using var table = new TestGame(alice: new(Deck: ["Mountain"]), carol: new());
        table.SetTurn(table.Alice);
        var game = table.Game;
        game.BecomeMonarch(table.Bob);
        var changes = table.Record<MonarchChangedEvent>();
        game.PreventBecomingMonarchThisTurn(table.Alice);

        Assert.False(game.BecomeMonarch(table.Alice));
        Assert.Same(table.Bob, game.Monarch);
        await table.BeginStepAsync(StepStateType.End);
        Assert.False(game.BecomeMonarch(table.Alice));
        Assert.Empty(changes);

        await table.RunTurnAsync(table.Alice);
        Assert.Same(table.Bob, game.Monarch);
        Assert.True(game.BecomeMonarch(table.Alice));
        Assert.Same(table.Alice, Assert.Single(changes).NewMonarch);
    }

    [Fact]
    public async Task AQueuedConcessionPassesTheCrownToTheActivePlayer()
    {
        using var table = new TestGame(carol: new());
        table.SetTurn(table.Alice);
        var game = table.Game;
        game.BecomeMonarch(table.Carol);
        game.BecomeMonarch(table.Bob);
        var changes = table.Record<MonarchChangedEvent>();

        var conceded = game.ConcedeWhenNextChecked(table.Bob);
        await table.ResolveAsync();
        Assert.True(conceded.IsCompletedSuccessfully);

        Assert.Same(table.Alice, game.Monarch);
        Assert.Same(table.Bob, Assert.Single(changes).PreviousMonarch);
        Assert.False(game.BecomeMonarch(table.Bob));
    }

    [Fact]
    public async Task ANewTurnUsesItsOwnSeatBeforeTheFirstStep()
    {
        using var table = new TestGame(carol: new(Deck: ["Mountain"]));
        table.SetTurn(table.Alice);
        var game = table.Game;
        game.BecomeMonarch(table.Bob);
        table.Services.EventBus.Subscribe<TurnStartedEvent>(_ => game.Leave(table.Bob, LeaveReason.Conceded));

        await table.RunTurnAsync(table.Carol);

        Assert.True(table.Bob.HasLost);
        Assert.Same(table.Carol, game.Monarch);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SuccessionSkipsTheActiveSeatWhenLostOrBarred(bool activeLeaves)
    {
        using var table = new TestGame(carol: new());
        table.SetTurn(table.Alice);
        var game = table.Game;
        var departing = activeLeaves ? table.Alice : table.Carol;
        game.BecomeMonarch(departing);
        if (!activeLeaves) game.PreventBecomingMonarchThisTurn(table.Alice);

        game.Leave(departing, LeaveReason.Conceded);

        Assert.Same(table.Bob, game.Monarch);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BatchSuccessionSkipsEveryLoserAndBarredSeat(bool activeAlreadyLeft)
    {
        using var table = new TestGame(carol: new(), dave: new(), erin: new());
        table.SetTurn(table.Alice);
        var game = table.Game;
        var dave = table.Players[3];
        var bears = (Card)table.Place(table.Bob, "Grizzly Bears");
        game.BecomeMonarch(table.Bob);
        game.PreventBecomingMonarchThisTurn(table.Carol);
        if (activeAlreadyLeft) game.Leave(table.Alice, LeaveReason.Conceded);

        var changes = table.Record<MonarchChangedEvent>();
        var lossViews = new List<(Player Leaver, Player? Holder)>();
        Player? holderAtRemoval = null;
        var departureFlagsAtTransfer = (false, false);
        var bearsPresentAtTransfer = false;
        table.Services.EventBus.Subscribe<MonarchChangedEvent>(_ =>
        {
            departureFlagsAtTransfer = (table.Alice.HasLost, table.Bob.HasLost);
            bearsPresentAtTransfer = !bears.HasLeftTheGame;
        });
        table.Services.EventBus.Subscribe<CardMovedEvent>(e =>
        {
            if (ReferenceEquals(e.DepartedCard, bears)) holderAtRemoval = game.Monarch;
        });
        table.Services.EventBus.Subscribe<PlayerLostEvent>(e => lossViews.Add((e.Player, game.Monarch)));

        if (!activeAlreadyLeft) table.Alice.PoisonCounters = 10;
        table.Bob.PoisonCounters = 10;
        Assert.True(table.CheckStateBasedActions());

        Assert.Equal((true, true), departureFlagsAtTransfer);
        Assert.True(bearsPresentAtTransfer);
        Assert.True(bears.HasLeftTheGame);
        Assert.Same(dave, holderAtRemoval);
        Assert.Same(dave, game.Monarch);
        Assert.Equal((table.Bob, dave), (Assert.Single(changes).PreviousMonarch, changes[0].NewMonarch));
        Assert.Equal(activeAlreadyLeft ? 1 : 2, lossViews.Count);
        Assert.All(lossViews, view => Assert.Same(dave, view.Holder));
    }

    [Fact]
    public void WithNoEligibleSuccessorTheGameContinuesWithoutAMonarch()
    {
        using var table = new TestGame(carol: new(), dave: new());
        table.SetTurn(table.Alice);
        var game = table.Game;
        game.BecomeMonarch(table.Bob);
        game.PreventBecomingMonarchThisTurn(table.Alice);
        game.PreventBecomingMonarchThisTurn(table.Carol);
        game.PreventBecomingMonarchThisTurn(table.Players[3]);
        var changes = table.Record<MonarchChangedEvent>();

        game.Leave(table.Bob, LeaveReason.Conceded);

        Assert.Null(game.Monarch);
        Assert.Equal((table.Bob, null), (Assert.Single(changes).PreviousMonarch, changes[0].NewMonarch));
        Assert.Null(game.Standing.Winner);
    }

    [Fact]
    public void SuccessionWrapsAroundFromABarredActiveSeat()
    {
        using var table = new TestGame(carol: new(), dave: new(), erin: new());
        var game = table.Game;
        var dave = table.Players[3];
        var erin = table.Players[4];
        table.SetTurn(dave);
        game.BecomeMonarch(table.Carol);
        game.PreventBecomingMonarchThisTurn(dave);
        game.PreventBecomingMonarchThisTurn(erin);
        game.PreventBecomingMonarchThisTurn(table.Alice);
        var changes = table.Record<MonarchChangedEvent>();

        game.Leave(table.Carol, LeaveReason.Conceded);

        Assert.Same(table.Bob, game.Monarch);
        Assert.Same(table.Bob, Assert.Single(changes).NewMonarch);
    }

    [Fact]
    public void ADepartureWithoutTheMonarchDoesNotChangeTheHolder()
    {
        using var table = new TestGame(carol: new());
        table.SetTurn(table.Alice);
        var game = table.Game;
        game.BecomeMonarch(table.Bob);
        var changes = table.Record<MonarchChangedEvent>();

        game.Leave(table.Alice, LeaveReason.Conceded);

        Assert.Empty(changes);
        Assert.Same(table.Bob, game.Monarch);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheEndOfTheGameDoesNotCauseSuccession(bool draw)
    {
        using var table = new TestGame();
        table.SetTurn(table.Alice);
        var game = table.Game;
        var bears = (Card)table.Place(table.Bob, "Grizzly Bears");
        game.BecomeMonarch(table.Bob);
        var changes = table.Record<MonarchChangedEvent>();

        if (draw) game.Leave(table.Players, LeaveReason.Draw);
        else game.Leave(table.Bob, LeaveReason.Conceded);

        Assert.Same(draw ? null : table.Alice, game.Standing.Winner);
        Assert.False(game.BecomeMonarch(table.Alice));
        Assert.Empty(changes);
        Assert.False(bears.HasLeftTheGame);
        Assert.Equal(0, table.Services.Triggers.PendingCount);
    }

    [Fact]
    public void ACopyKeepsItsOwnMonarchRestrictionAndDepartedTurnSeat()
    {
        using var table = new TestGame(carol: new(), dave: new(), erin: new());
        var game = table.Game;
        var dave = table.Players[3];
        table.SetTurn(table.Alice);
        game.BecomeMonarch(dave);
        game.PreventBecomingMonarchThisTurn(table.Bob);
        game.Leave(table.Alice, LeaveReason.Conceded);
        var liveChanges = table.Record<MonarchChangedEvent>();

        var fork = SandboxGame.From(table.Players, new GameRandom(1), _ => new ScriptedAgent());
        var copy = fork.Game;
        var copiedBob = fork.State.PlayerFor(table.Bob);
        var copiedCarol = fork.State.PlayerFor(table.Carol);
        var copiedDave = fork.State.PlayerFor(dave);
        var copyChanges = new List<MonarchChangedEvent>();
        fork.Bus.Subscribe<MonarchChangedEvent>(copyChanges.Add);
        Assert.Same(copiedDave, copy.Monarch);
        Assert.False(copy.BecomeMonarch(copiedBob));
        Assert.False(copy.BecomeMonarch(table.Carol));

        using (copy.EnterScope()) copy.Leave(copiedDave, LeaveReason.Conceded);

        Assert.Same(copiedCarol, copy.Monarch);
        Assert.Equal((copiedDave, copiedCarol), (Assert.Single(copyChanges).PreviousMonarch, copyChanges[0].NewMonarch));
        Assert.False(dave.HasLost);
        Assert.Same(dave, game.Monarch);
        Assert.Empty(liveChanges);

        using var other = new TestGame();
        Assert.False(game.BecomeMonarch(other.Bob));
        Assert.Null(other.Game.Monarch);
    }
}
