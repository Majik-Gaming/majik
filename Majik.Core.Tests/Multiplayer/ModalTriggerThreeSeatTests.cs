using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class ModalTriggerThreeSeatTests
{
    [Fact]
    [ThreeSeatProof("Etherwrought Page", 1, OpponentWordings.EachOpponent, 3)]
    public async Task TheUpkeepModeTakesOneLifeFromBothOpponents()
    {
        using var game = new TestGame(carol: new());
        game.Place(game.Alice, "Etherwrought Page");
        game.Script(game.Alice).QueueMode(2);
        game.SetTurn(game.Alice);
        await game.BeginStepAsync(StepStateType.Upkeep);
        await game.ResolveAsync();

        Assert.Equal(new[] { 20, 19, 19 }, game.Players.Select(player => player.LifeTotal));
    }

    [Fact]
    [ThreeSeatProof("Inquisitor Exarch", 1, OpponentWordings.TargetOpponent, 2)]
    public async Task TheLifeLossModeCanTargetEitherOpponent()
    {
        foreach (var seat in new[] { 1, 2 })
        {
            using var game = new TestGame(carol: new());
            var chosen = game.Players[seat];
            var other = game.Players[3 - seat];
            game.Script(game.Alice).QueueMode(1);
            game.Script(game.Alice).QueueTargets([chosen]);
            await game.EnterAsync(game.Alice, "Inquisitor Exarch");
            await game.ResolveAsync();

            var targets = Assert.Single(game.Script(game.Alice).TargetRequestsSeen).LegalCandidates;
            Assert.Equal(new object[] { game.Bob, game.Carol }, targets);
            Assert.Equal(18, chosen.LifeTotal);
            Assert.Equal(20, other.LifeTotal);
            Assert.Equal(20, game.Alice.LifeTotal);
        }
    }

    [Fact]
    [ThreeSeatProof("Shambling Ghast", 1, OpponentWordings.AnOpponent, 1)]
    public async Task TheDeathTriggerCanShrinkASecondOpponentsCreature()
    {
        using var game = new TestGame(carol: new());
        var source = game.Place(game.Alice, "Shambling Ghast");
        var own = game.Place(game.Alice, "Ornithopter");
        var first = game.Place(game.Bob, "Ornithopter");
        var second = (Permanent)game.Place(game.Carol, "Ornithopter");
        game.Script(game.Alice).QueueMode(0);
        game.Script(game.Alice).QueueTargets([second]);
        game.Leave(source, ZoneType.Graveyard);
        await game.ResolveAsync();

        var targets = Assert.Single(game.Script(game.Alice).TargetRequestsSeen).LegalCandidates;
        Assert.Equal(new object[] { first, second }, targets);
        Assert.Equal(ZoneType.Battlefield, own.Zone);
        Assert.Equal(ZoneType.Battlefield, first.Zone);
        Assert.Equal(ZoneType.Battlefield, second.Zone);
        Assert.Equal(1, second.GetEffectiveToughness());
    }

    [Fact]
    [ThreeSeatProof("Deceiver Exarch", 2, OpponentWordings.AnOpponent, 2)]
    public async Task TheTapModeCanTargetEitherOpponentsPermanent()
    {
        foreach (var seat in new[] { 1, 2 })
        {
            using var game = new TestGame(carol: new());
            var own = (Permanent)game.Place(game.Alice, "Forest");
            var chosen = (Permanent)game.Place(game.Players[seat], "Island");
            var other = (Permanent)game.Place(game.Players[3 - seat], "Mountain");
            game.Script(game.Alice).QueueMode(1);
            game.Script(game.Alice).QueueTargets([chosen]);
            await game.EnterAsync(game.Alice, "Deceiver Exarch");
            await game.ResolveAsync();

            var targets = Assert.Single(game.Script(game.Alice).TargetRequestsSeen).LegalCandidates;
            Assert.Contains(chosen, targets);
            Assert.Contains(other, targets);
            Assert.DoesNotContain(own, targets);
            Assert.True(chosen.IsTapped);
            Assert.False(other.IsTapped);
        }
    }
}
