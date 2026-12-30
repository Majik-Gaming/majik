using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class ThreeSeatJoinedTargetGames
{
    [Fact]
    [ThreeSeatProof("Gurmag Rakshasa", 2, OpponentWordings.AnOpponent)]
    public async Task EachPumpHasItsOwnSide()
    {
        using var game = Table();
        var own = (Permanent)game.Place(game.Alice, "Hill Giant");
        var first = (Permanent)game.Place(game.Bob, "Hill Giant");
        var second = (Permanent)game.Place(game.Carol, "Hill Giant");
        game.Script(game.Alice).QueueTargets([second]);
        game.Script(game.Alice).QueueTargets([own]);
        await game.EnterAsync(game.Alice, "Gurmag Rakshasa");
        await game.ResolveAsync();

        Assert.Collection(game.Script(game.Alice).TargetRequestsSeen,
            request => Assert.True(request.LegalCandidates.ToHashSet().SetEquals([first, second])),
            request => Assert.Contains(own, request.LegalCandidates));
        Assert.Equal(5, own.GetEffectivePower());
        Assert.Equal(3, first.GetEffectivePower());
        Assert.Equal(1, second.GetEffectivePower());
    }

    [Fact]
    [ThreeSeatProof("Manticore of the Gauntlet", 1, OpponentWordings.TargetOpponent)]
    public async Task EntryPutsTheCounterOnACreatureAndDamagesOnlyTheChosenOpponent()
    {
        using var game = Table();
        var own = (Permanent)game.Place(game.Alice, "Hill Giant");
        game.Script(game.Alice).QueueTargets([own]);
        game.Script(game.Alice).QueueTargets([game.Carol]);
        await game.EnterAsync(game.Alice, "Manticore of the Gauntlet");
        await game.ResolveAsync();

        Assert.True(game.Script(game.Alice).TargetRequestsSeen[1].LegalCandidates.ToHashSet().SetEquals([game.Bob, game.Carol]));
        Assert.Equal(1, own.Counters.Count(CounterType.MinusOneMinusOne));
        Assert.Equal((20, 20, 17), (game.Alice.LifeTotal, game.Bob.LifeTotal, game.Carol.LifeTotal));
    }

    [Fact]
    [ThreeSeatProof("Inquisitor Greyfax", 3, OpponentWordings.AnOpponent)]
    public async Task ActivationCanTapEitherOpponentsCreature()
    {
        using var game = Table();
        var source = (Permanent)game.Place(game.Alice, "Inquisitor Greyfax");
        var first = (Permanent)game.Place(game.Bob, "Hill Giant");
        var second = (Permanent)game.Place(game.Carol, "Hill Giant");
        source.ClearSummoningSickness();
        game.AddMana(game.Alice, "1");
        Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(source.Abilities.OfType<ActivatedAbility>()), second));
        await game.ResolveAsync();

        Assert.True(Assert.Single(game.Script(game.Alice).TargetRequestsSeen).LegalCandidates.ToHashSet().SetEquals([first, second]));
        Assert.False(first.IsTapped);
        Assert.True(second.IsTapped);
        Assert.Contains(game.Alice.Zones.Battlefield.CardsView, card => card is Permanent { IsToken: true, Name: "Clue Token" });
    }

    [Fact]
    [ThreeSeatProof("Hazel's Nocturne", 1, OpponentWordings.EachOpponent)]
    public async Task ReturningOneCardStillDrainsBothOpponentsAndGainsLifeOnce()
    {
        using var game = Table();
        var dead = game.Place(game.Alice, "Hill Giant", ZoneType.Graveyard);
        game.AddMana(game.Alice, "3B");
        Assert.True(await game.CastAsync(game.Alice, game.Place(game.Alice, "Hazel's Nocturne", ZoneType.Hand), dead));
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Hand, dead.Zone);
        Assert.Equal((22, 18, 18), (game.Alice.LifeTotal, game.Bob.LifeTotal, game.Carol.LifeTotal));
    }

    [Theory]
    [ThreeSeatCase("Roiling Waters", 1, OpponentWordings.AnOpponent, "5UU", true)]
    [ThreeSeatCase("Sea God's Revenge", 1, OpponentWordings.AnOpponent, "5U", false)]
    public async Task TheReturnRequestCanChooseCreaturesFromBothOpponents(string name, string mana, bool draws)
    {
        using var game = Table();
        var own = game.Place(game.Alice, "Hill Giant");
        var first = game.Place(game.Bob, "Hill Giant");
        var second = game.Place(game.Carol, "Hill Giant");
        game.AddMana(game.Alice, mana);
        game.Script(game.Alice).QueueTargets([first, second]);
        if (draws) game.Script(game.Alice).QueueTargets([game.Carol]);
        Assert.True(await game.CastAsync(game.Alice, game.Place(game.Alice, name, ZoneType.Hand)));
        await game.ResolveAsync();

        Assert.True(game.Script(game.Alice).TargetRequestsSeen[0].LegalCandidates.ToHashSet().SetEquals([first, second]));
        Assert.Equal(ZoneType.Battlefield, own.Zone);
        Assert.Equal(ZoneType.Hand, first.Zone);
        Assert.Equal(ZoneType.Hand, second.Zone);
        Assert.Equal(draws ? 3 : 1, game.Carol.Zones.Hand.Count);
        Assert.Equal(1, game.Bob.Zones.Hand.Count);
    }

    private static TestGame Table()
    {
        var game = new TestGame(carol: new());
        game.SetTurn(game.Alice);
        foreach (var seat in game.Players)
            for (var i = 0; i < 3; i++) game.Place(seat, "Forest", ZoneType.Library);
        return game;
    }
}
