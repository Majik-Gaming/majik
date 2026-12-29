using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

/// <summary>Triggers of a permanent's entry, attack, death and its controller's casts that damage or drain an opponent, at three seats
/// (CR 102.2, 102.3).</summary>
public sealed class SourceDamageThreeSeatTests
{
    [Fact]
    [ThreeSeatProof("Careless Celebrant", 1, OpponentWordings.AnOpponent)]
    public Task TheCelebrantsDeathDamagesACreatureOfTheThirdSeat() =>
        OnlyTheThirdSeatsCreatureDies("Careless Celebrant", dies: true);

    [Fact]
    [ThreeSeatProof("Skysovereign, Consul Flagship", 2, OpponentWordings.AnOpponent)]
    public Task TheFlagshipsEntryDamagesACreatureOfTheThirdSeat() =>
        OnlyTheThirdSeatsCreatureDies("Skysovereign, Consul Flagship", dies: false);

    [Fact]
    [ThreeSeatProof("Lava-Field Overlord", 3, OpponentWordings.AnOpponent)]
    public Task TheOverlordsEntryDamagesACreatureOfTheThirdSeat() =>
        OnlyTheThirdSeatsCreatureDies("Lava-Field Overlord", dies: false);

    [Fact]
    [ThreeSeatProof("Klingon Strike Force", 3, OpponentWordings.EachOpponent)]
    public Task TheStrikeForcesDeathDamagesBothOpponents() => BothOpponentsLose("Klingon Strike Force", 2, dies: true);

    [Fact]
    [ThreeSeatProof("Red Dragon", 2, OpponentWordings.EachOpponent)]
    public Task TheDragonsEntryDamagesBothOpponents() => BothOpponentsLose("Red Dragon", 4, dies: false);

    [Fact]
    [ThreeSeatProof("Knight Paladin", 2, OpponentWordings.EachOpponent)]
    public Task TheVehiclesEntryDamagesBothOpponents() => BothOpponentsLose("Knight Paladin", 4, dies: false);

    [Fact]
    [ThreeSeatProof("Longshot, Rebel Bowman", 3, OpponentWordings.EachOpponent)]
    public async Task CastingANoncreatureSpellDamagesBothOpponents()
    {
        using var game = new TestGame(carol: new());
        game.SetTurn(game.Alice);
        game.Place(game.Alice, "Longshot, Rebel Bowman");
        var spell = game.Place(game.Alice, "Darksteel Relic", ZoneType.Hand);

        (await game.CastAsync(game.Alice, spell)).Should().BeTrue();
        await game.ResolveAsync();

        game.Alice.LifeTotal.Should().Be(20);
        game.Bob.LifeTotal.Should().Be(18);
        game.Carol.LifeTotal.Should().Be(18);
    }

    [Fact]
    [ThreeSeatProof("Storm Caller", 1, OpponentWordings.EachOpponent)]
    public Task TheCallersEntryDamagesBothOpponents() => BothOpponentsLose("Storm Caller", 2, dies: false);

    [Fact]
    [ThreeSeatProof("Shroudstomper", 2, OpponentWordings.EachOpponent)]
    public Task TheStompersEntryDrainsBothOpponents() =>
        BothOpponentsLose("Shroudstomper", 2, dies: false, gained: 2);

    [Fact]
    [ThreeSeatProof("Scuttling Doom Engine", 2, OpponentWordings.TargetOpponent)]
    public async Task TheEnginesDeathDamagesOnlyTheOpponentItTargets()
    {
        using var game = new TestGame(carol: new());
        game.SetTurn(game.Alice);
        var source = (Permanent)game.Place(game.Alice, "Scuttling Doom Engine");
        game.Script(game.Alice).QueueTargets([game.Carol]);

        game.Leave(source, ZoneType.Graveyard);
        await game.ResolveAsync();

        game.Alice.LifeTotal.Should().Be(20);
        game.Bob.LifeTotal.Should().Be(20);
        game.Carol.LifeTotal.Should().Be(14);
    }

    private static async Task OnlyTheThirdSeatsCreatureDies(string name, bool dies)
    {
        using var game = new TestGame(carol: new());
        game.SetTurn(game.Alice);
        var bobs = game.Place(game.Bob, "Grizzly Bears");
        var carols = game.Place(game.Carol, "Grizzly Bears");
        game.Script(game.Alice).QueueTargets([carols]);

        if (dies) game.Leave((Permanent)game.Place(game.Alice, name), ZoneType.Graveyard);
        else game.Enter(game.Alice, name);
        await game.ResolveAsync();

        carols.Zone.Should().Be(ZoneType.Graveyard);
        bobs.Zone.Should().Be(ZoneType.Battlefield);
    }

    private static async Task BothOpponentsLose(string name, int amount, bool dies, int gained = 0)
    {
        using var game = new TestGame(alice: new(Deck: ["Mountain", "Mountain"]), carol: new());
        game.SetTurn(game.Alice);

        if (dies) game.Leave((Permanent)game.Place(game.Alice, name), ZoneType.Graveyard);
        else game.Enter(game.Alice, name);
        await game.ResolveAsync();

        game.Alice.LifeTotal.Should().Be(20 + gained);
        game.Bob.LifeTotal.Should().Be(20 - amount);
        game.Carol.LifeTotal.Should().Be(20 - amount);
    }
}
