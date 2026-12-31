using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class PreventionReleaseThreeSeatTests
{
    [Fact]
    [ThreeSeatProof("Constable Odo", 1, OpponentWordings.AnOpponent, 1)]
    public async Task EitherOpponentsCreatureCanGetBothStunCountersEvenIfItIsAlreadyTapped()
    {
        using var game = new TestGame(carol: new());
        var own = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var bob = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var carol = (Permanent)game.Place(game.Carol, "Hill Giant");
        carol.Tap();
        var script = game.Script(game.Alice);
        script.QueueMode(0);
        script.QueueTargets([carol]);

        await game.EnterAsync(game.Alice, "Constable Odo");
        await game.ResolveAsync();

        var request = Assert.Single(script.TargetRequestsSeen);
        Assert.Contains(bob, request.LegalCandidates);
        Assert.Contains(carol, request.LegalCandidates);
        Assert.DoesNotContain(own, request.LegalCandidates);
        Assert.Equal(2, carol.Counters.Count(CounterType.Stun)); // CR 122.1d
        Assert.All(new[] { own, bob }, other =>
        {
            Assert.False(other.IsTapped);
            Assert.Equal(0, other.Counters.Count(CounterType.Stun));
        });
    }

    [Fact]
    [ThreeSeatProof("Gimli, Counter of Kills", 2, OpponentWordings.AnOpponent)]
    public async Task OnlyTheControllerOfEachOpponentsDyingCreatureIsDamaged()
    {
        using var game = new TestGame(carol: new());
        game.Place(game.Alice, "Gimli, Counter of Kills");
        var loan = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        loan.ChangeController(game.Bob);
        game.Leave(loan, ZoneType.Graveyard); // CR 603.10a
        await game.ResolveAsync();
        Assert.Equal([20, 19, 20], game.Players.Select(seat => seat.LifeTotal));

        game.Leave(game.Place(game.Carol, "Hill Giant"), ZoneType.Graveyard);
        game.Leave(game.Place(game.Alice, "Hill Giant"), ZoneType.Graveyard);
        await game.ResolveAsync();
        Assert.Equal([20, 19, 19], game.Players.Select(seat => seat.LifeTotal));
    }

    [Fact]
    [ThreeSeatProof("Vraan, Executioner Thane", 1, OpponentWordings.EachOpponent)]
    public async Task AnotherCreatureDyingDrainsBothOpponentsOnceInTheTurn()
    {
        using var game = new TestGame(carol: new());
        game.SetTurn(game.Carol);
        game.Place(game.Carol, "Vraan, Executioner Thane");
        game.Leave(game.Place(game.Bob, "Grizzly Bears"), ZoneType.Graveyard);
        await game.ResolveAsync();
        Assert.Equal([20, 20, 20], game.Players.Select(seat => seat.LifeTotal));

        for (var i = 0; i < 2; i++)
        {
            game.Leave(game.Place(game.Carol, "Grizzly Bears"), ZoneType.Graveyard);
            await game.ResolveAsync();
            Assert.Equal([18, 18, 22], game.Players.Select(seat => seat.LifeTotal));
        }
    }
}
