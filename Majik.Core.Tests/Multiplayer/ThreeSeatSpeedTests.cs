using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.Keywords;
using Majik.Core.Primitives;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class ThreeSeatSpeedTests
{
    [Fact]
    [ThreeSeatProof("Aether Syphon", 3, OpponentWordings.EachOpponent)]
    public async Task AetherSyphonMillsBothOpponentsAtMaxSpeed()
    {
        using var game = new TestGame(carol: new());
        game.Place(game.Alice, "Aether Syphon");
        foreach (var player in new[] { game.Alice, game.Bob, game.Carol })
            for (var card = 0; card < 3; card++) game.Place(player, "Island", ZoneType.Library);
        SpeedRules.Change(game.Alice, 4);

        Fx.DrawCardsForTests(game.Alice, 1);
        await game.ResolveAsync();

        game.Alice.Zones.Library.Count.Should().Be(2);
        game.Bob.Zones.Library.Count.Should().Be(1);
        game.Carol.Zones.Library.Count.Should().Be(1);
    }

    [Fact]
    [ThreeSeatProof("Embalmed Ascendant", 3, OpponentWordings.EachOpponent)]
    public async Task EmbalmedAscendantDrainsBothOpponentsAtMaxSpeed()
    {
        using var game = new TestGame(carol: new());
        game.Place(game.Alice, "Embalmed Ascendant");
        var creature = game.Place(game.Alice, "Grizzly Bears");
        SpeedRules.Change(game.Alice, 4);

        game.Leave(creature, ZoneType.Graveyard);
        await game.ResolveAsync();

        game.Alice.LifeTotal.Should().Be(21);
        game.Bob.LifeTotal.Should().Be(19);
        game.Carol.LifeTotal.Should().Be(19);
    }

    [Fact]
    [ThreeSeatProof("Gastal Thrillseeker", 2, OpponentWordings.TargetOpponent)]
    public async Task GastalThrillseekerDamagesTheChosenThirdSeat()
    {
        using var game = new TestGame(carol: new());
        var creature = game.Place(game.Alice, "Gastal Thrillseeker", ZoneType.Hand);
        game.AddMana(game.Alice, "BR");
        game.Script(game.Alice).QueueTargets([game.Carol]);

        (await game.CastAsync(game.Alice, creature)).Should().BeTrue();
        await game.ResolveAsync();

        game.Alice.LifeTotal.Should().Be(21);
        game.Bob.LifeTotal.Should().Be(20);
        game.Carol.LifeTotal.Should().Be(19);
    }

    [Fact]
    [ThreeSeatProof("Perilous Snare", 2, OpponentWordings.AnOpponent)]
    public async Task PerilousSnareExilesTheChosenThirdSeatsPermanentUntilItLeaves()
    {
        using var game = new TestGame(carol: new());
        var snare = game.Place(game.Alice, "Perilous Snare", ZoneType.Hand);
        var spared = game.Place(game.Bob, "Grizzly Bears");
        var target = game.Place(game.Carol, "Grizzly Bears");
        game.AddMana(game.Alice, "2W");
        game.Script(game.Alice).QueueTargets([target]);

        (await game.CastAsync(game.Alice, snare)).Should().BeTrue();
        await game.ResolveAsync();

        target.Zone.Should().Be(ZoneType.Exile);
        spared.IsPresentOnBattlefield.Should().BeTrue();
        game.Leave(snare, ZoneType.Graveyard);
        target.IsPresentOnBattlefield.Should().BeTrue();
    }
}
