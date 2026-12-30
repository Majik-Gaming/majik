using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

/// <summary>CR 109.5, 611.3a, 800.4a: a count of what opponents have follows both seats as they come and go.</summary>
public sealed class CountedOpponentsThreeSeatTests
{
    [Theory]
    [ThreeSeatCase("Copperhoof Vorrac", 1, OpponentWordings.AnOpponent, "Forest", ZoneType.Battlefield, 2, 2, true)]
    [ThreeSeatCase("Crusading Knight", 2, OpponentWordings.AnOpponent, "Swamp", ZoneType.Battlefield, 2, 2, true)]
    [ThreeSeatCase("Gaea's Avenger", 1, OpponentWordings.AnOpponent, "Darksteel Relic", ZoneType.Battlefield, 1, 1, true)]
    [ThreeSeatCase("Marauding Knight", 2, OpponentWordings.AnOpponent, "Plains", ZoneType.Battlefield, 2, 2, true)]
    [ThreeSeatCase("Scourge of Geier Reach", 1, OpponentWordings.AnOpponent, "Grizzly Bears", ZoneType.Battlefield, 3, 3, true)]
    [ThreeSeatCase("Wight of Precinct Six", 1, OpponentWordings.AnOpponent, "Grizzly Bears", ZoneType.Graveyard, 1, 1, true)]
    [ThreeSeatCase("Wilderness Elemental", 2, OpponentWordings.AnOpponent, "Stomping Ground", ZoneType.Battlefield, 0, 3, false)]
    public void EachOpponentAddsOneUntilThatOpponentLeaves(string name, string fixture, ZoneType zone, int power,
        int toughness, bool addsToughness)
    {
        using var game = new TestGame(carol: new(), playersGame: true);
        game.Place(game.Alice, fixture, zone);
        var source = (Permanent)game.Place(game.Alice, name);

        Holds(0);
        game.Place(game.Carol, fixture, zone);
        Holds(1);
        game.Place(game.Bob, fixture, zone);
        Holds(2);
        game.Game.Leave(game.Carol, LeaveReason.Conceded);
        Holds(1);

        void Holds(int count) => Assert.Equal((power + count, toughness + (addsToughness ? count : 0)),
            (source.GetEffectivePower(), source.GetEffectiveToughness()));
    }
}
