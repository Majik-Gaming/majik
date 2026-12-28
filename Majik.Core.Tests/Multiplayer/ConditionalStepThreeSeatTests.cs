using Majik.Core.CardData;
using Majik.Core.Events;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class ConditionalStepThreeSeatTests
{
    [Fact]
    [ThreeSeatProof("Fevered Visions", 1, OpponentWordings.EachPlayer)]
    [ThreeSeatProof("Fevered Visions", 1, OpponentWordings.AnOpponent)]
    public async Task EverySeatDrawsOnItsEndStepAndOnlyOpponentsTakeDamage()
    {
        using var game = new TestGame(carol: new());
        game.Place(game.Alice, "Fevered Visions");
        foreach (var player in game.Players)
        {
            for (var i = 0; i < 3; i++) game.Place(player, "Island", ZoneType.Hand);
            game.Place(player, "Island", ZoneType.Library);
        }
        var draws = game.Record<CardDrawnEvent>();
        foreach (var player in game.Players)
        {
            draws.Clear();
            game.SetTurn(player);
            await game.BeginStepAsync(StepStateType.End);
            Assert.Same(player, Assert.Single(draws).Player);
            Assert.Equal(4, player.Zones.Hand.Count);
            Assert.Equal(player == game.Alice ? 20 : 18, player.LifeTotal);
        }
    }

    [Fact]
    [ThreeSeatProof("Razor Pendulum", 1, OpponentWordings.EachPlayer)]
    public async Task OnlyTheStepPlayersLifeIsChecked()
    {
        using var game = new TestGame(carol: new());
        game.Place(game.Alice, "Razor Pendulum");
        foreach (var player in game.Players) player.LifeTotal = 5;
        foreach (var player in game.Players)
        {
            var before = game.Players.Select(seat => seat.LifeTotal).ToArray();
            game.SetTurn(player);
            await game.BeginStepAsync(StepStateType.End);
            Assert.Equal(before.Select((life, seat) => game.Players[seat] == player ? life - 2 : life),
                game.Players.Select(seat => seat.LifeTotal));
        }
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [ThreeSeatCase("Scalding Tongs", 1, OpponentWordings.TargetOpponent, 3)]
    [ThreeSeatCase("Thumbscrews", 1, OpponentWordings.TargetOpponent, 5)]
    public async Task TheHandCountTriggerCanHitTheThirdSeat(string name, int hand)
    {
        using var game = new TestGame(carol: new());
        game.Place(game.Alice, name);
        for (var i = 0; i < hand; i++) game.Place(game.Alice, "Island", ZoneType.Hand);
        game.Script(game.Alice).QueueTargets([game.Carol]);
        game.SetTurn(game.Alice);
        await game.BeginStepAsync(StepStateType.Upkeep);
        Assert.Equal(19, game.Carol.LifeTotal);
        Assert.Equal(20, game.Bob.LifeTotal);
        Assert.Equal(20, game.Alice.LifeTotal);
    }
}
