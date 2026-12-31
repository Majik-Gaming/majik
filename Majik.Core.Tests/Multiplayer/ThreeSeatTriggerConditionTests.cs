using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

/// <summary>Item 355933058, CR 603.4, 102.2-102.3: lines with an intervening "if" whose instruction names opponents, at
/// three seats.</summary>
public class ThreeSeatTriggerConditionTests
{
    private readonly TestGame _game = new(carol: new());

    [Fact]
    [ThreeSeatProof("Ghitu Journeymage", 1, OpponentWordings.EachOpponent)]
    public async Task GhituJourneymage_DealsDamageToEachOpponent()
    {
        _game.Place(_game.Alice, "Snapcaster Mage");
        await EachOpponentTakesTwo("Ghitu Journeymage");
    }

    [Fact]
    [ThreeSeatProof("Turret Ogre", 2, OpponentWordings.EachOpponent)]
    public async Task TurretOgre_DealsDamageToEachOpponent()
    {
        _game.Place(_game.Alice, "Craw Wurm");
        await EachOpponentTakesTwo("Turret Ogre");
    }

    [Fact]
    [ThreeSeatProof("Moonlit Scavengers", 1, OpponentWordings.AnOpponent)]
    public async Task MoonlitScavengers_ReturnsACreatureOfTheSecondOpponent()
    {
        _game.Place(_game.Alice, "Darksteel Relic");
        var bobs = _game.Place(_game.Bob, "Grizzly Bears");
        var carols = _game.Place(_game.Carol, "Grizzly Bears");
        _game.Script(_game.Alice).QueueTargets([carols]);

        _game.Enter(_game.Alice, "Moonlit Scavengers");
        await _game.ResolveAsync();

        carols.Zone.Should().Be(ZoneType.Hand);
        _game.Carol.Zones.Hand.GetCards().Should().Contain(carols);
        bobs.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Fact]
    [ThreeSeatProof("Ubul Sar Gatekeepers", 1, OpponentWordings.AnOpponent)]
    public async Task UbulSarGatekeepers_ShrinksACreatureOfTheSecondOpponent()
    {
        _game.Place(_game.Alice, "Azorius Guildgate");
        _game.Place(_game.Alice, "Boros Guildgate");
        var bobs = _game.Place(_game.Bob, "Grizzly Bears");
        var carols = _game.Place(_game.Carol, "Grizzly Bears");
        _game.Script(_game.Alice).QueueTargets([carols]);

        _game.Enter(_game.Alice, "Ubul Sar Gatekeepers");
        await _game.ResolveAsync();

        carols.Zone.Should().Be(ZoneType.Graveyard);
        bobs.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Fact]
    [ThreeSeatProof("Lurking Chupacabra", 1, OpponentWordings.AnOpponent)]
    public async Task LurkingChupacabraShrinksOnlyTheChosenOpponentsCreatureAfterExplore()
    {
        _game.Place(_game.Alice, "Lurking Chupacabra");
        var own = _game.Place(_game.Alice, "Grizzly Bears");
        var firstOpponents = _game.Place(_game.Bob, "Grizzly Bears");
        var secondOpponents = _game.Place(_game.Carol, "Grizzly Bears");

        _game.Enter(_game.Carol, "Cenote Scout");
        await _game.ResolveAsync();
        secondOpponents.Zone.Should().Be(ZoneType.Battlefield);

        _game.Script(_game.Alice).QueueTargets([secondOpponents]);
        _game.Enter(_game.Alice, "Cenote Scout");
        await _game.ResolveAsync();

        secondOpponents.Zone.Should().Be(ZoneType.Graveyard);
        firstOpponents.Zone.Should().Be(ZoneType.Battlefield);
        own.Zone.Should().Be(ZoneType.Battlefield);
    }

    private async Task EachOpponentTakesTwo(string card)
    {
        var life = _game.Players.Select(player => player.LifeTotal).ToArray();

        _game.Enter(_game.Alice, card);
        await _game.ResolveAsync();

        _game.Players.Select(player => player.LifeTotal).Should().Equal(life[0], life[1] - 2, life[2] - 2);
    }
}
