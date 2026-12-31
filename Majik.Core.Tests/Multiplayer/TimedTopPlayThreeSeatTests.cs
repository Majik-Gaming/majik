using Majik.Core.CardData;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class TimedTopPlayThreeSeatTests
{
    [Fact]
    [ThreeSeatProof("Fireglass Mentor", 1, OpponentWordings.AnOpponent)]
    public async Task EitherOpponentsLifeLossOpensOneWindowInTheSecondMainPhase()
    {
        for (var losingSeat = 0; losingSeat < 3; losingSeat++)
        {
            using var game = new TestGame(carol: new());
            var you = game.Alice;
            game.SetTurn(you);
            game.Place(you, "Fireglass Mentor");
            var other = game.Place(you, "Forest", ZoneType.Library);
            var chosen = game.Place(you, "Mountain", ZoneType.Library);
            game.Script(you).QueueFromRevealed(chosen);
            game.Players[losingSeat].LoseLife(1);

            await game.BeginStepAsync(StepStateType.PostCombatMain);

            var fires = losingSeat != 0;
            Assert.Equal(fires ? ZoneType.Exile : ZoneType.Library, other.Zone);
            Assert.Equal(fires ? ZoneType.Exile : ZoneType.Library, chosen.Zone);
            Assert.Null(other.RuntimeExileLandPlayAllowedPlayer);
            Assert.Same(fires ? you : null, chosen.RuntimeExileLandPlayAllowedPlayer);
        }
    }

    [Fact]
    [ThreeSeatProof("Hedron Detonator", 1, OpponentWordings.TargetOpponent)]
    public async Task AnArtifactCanDamageEitherOpponentAndOnlyTheChosenOne()
    {
        foreach (var chosenSeat in new[] { 1, 2 })
        {
            using var game = new TestGame(carol: new());
            var you = game.Alice;
            var chosen = game.Players[chosenSeat];
            var other = game.Players[3 - chosenSeat];
            game.Place(you, "Hedron Detonator");
            await game.EnterAsync(other, "Sol Ring");
            await game.ResolveAsync();
            Assert.Empty(game.Script(you).TargetRequestsSeen);

            game.Script(you).QueueTargets([chosen]);
            await game.EnterAsync(you, "Sol Ring");
            await game.ResolveAsync();

            Assert.Equal(new object[] { game.Bob, game.Carol }, Assert.Single(game.Script(you).TargetRequestsSeen).LegalCandidates);
            Assert.Equal(19, chosen.LifeTotal);
            Assert.Equal(20, other.LifeTotal);
            Assert.Equal(20, you.LifeTotal);
        }
    }
}
