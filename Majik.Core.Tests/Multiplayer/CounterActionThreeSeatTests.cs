using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class CounterActionThreeSeatTests
{
    [Fact]
    [ThreeSeatProof("High Perfect Morcant", 1, OpponentWordings.EachOpponent)]
    public async Task TheOpponentsOfTheElfTriggerBlightTheirOwnCreatures()
    {
        using var game = NewGame();
        var yours = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var first = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var second = (Permanent)game.Place(game.Carol, "Hill Giant");

        await game.EnterAsync(game.Alice, "High Perfect Morcant");
        await game.ResolveAsync();

        Assert.Equal(0, yours.Counters.Count(CounterType.MinusOneMinusOne));
        Assert.Equal(1, first.Counters.Count(CounterType.MinusOneMinusOne));
        Assert.Equal(1, second.Counters.Count(CounterType.MinusOneMinusOne));
    }

    [Fact]
    [ThreeSeatProof("Boggart Mischief", 2, OpponentWordings.EachOpponent)]
    public async Task AControlledGoblinDyingDrainsBothOpponents()
    {
        using var game = NewGame();
        game.Place(game.Alice, "Boggart Mischief");
        var other = game.Place(game.Bob, "Goblin Guide");
        var own = game.Place(game.Alice, "Goblin Guide");
        game.Leave(other, ZoneType.Graveyard);
        game.Leave(own, ZoneType.Graveyard);

        await game.ResolveAsync();

        Assert.Equal((21, 19, 19), (game.Alice.LifeTotal, game.Bob.LifeTotal, game.Carol.LifeTotal));
    }

    [Fact]
    [ThreeSeatProof("Dream Seizer", 2, OpponentWordings.EachOpponent)]
    public async Task PayingForDreamSeizerMakesBothOpponentsDiscard()
    {
        using var game = NewGame();
        game.Place(game.Alice, "Hill Giant");
        var own = game.Place(game.Alice, "Forest", ZoneType.Hand);
        var first = game.Place(game.Bob, "Forest", ZoneType.Hand);
        var second = game.Place(game.Carol, "Forest", ZoneType.Hand);
        game.Script(game.Alice).QueueYesNo(true);

        await game.EnterAsync(game.Alice, "Dream Seizer");
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Hand, own.Zone);
        Assert.Equal(ZoneType.Graveyard, first.Zone);
        Assert.Equal(ZoneType.Graveyard, second.Zone);
    }

    [Fact]
    [ThreeSeatProof("Sting-Slinger", 1, OpponentWordings.EachOpponent)]
    public async Task PayingForStingSlingerDamagesBothOpponents()
    {
        using var game = NewGame();
        var fodder = (Permanent)game.Place(game.Alice, "Hill Giant");
        var source = (Permanent)game.Place(game.Alice, "Sting-Slinger");
        source.ClearSummoningSickness();
        game.AddMana(game.Alice, "1R");
        game.Script(game.Alice).QueueChoice(_ => [fodder]);

        Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(
            source.Abilities.OfType<Majik.Core.Abilities.IActivatedAbility>())));
        Assert.Equal(1, fodder.Counters.Count(CounterType.MinusOneMinusOne));
        await game.ResolveAsync();

        Assert.Equal((20, 18, 18), (game.Alice.LifeTotal, game.Bob.LifeTotal, game.Carol.LifeTotal));
    }

    private static TestGame NewGame() => new(new TestSeat(), new TestSeat(), new TestSeat());
}
