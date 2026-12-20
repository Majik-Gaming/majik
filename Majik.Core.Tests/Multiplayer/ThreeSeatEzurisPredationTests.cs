using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class ThreeSeatEzurisPredationTests
{
    [Fact]
    [ThreeSeatProof("Ezuri's Predation", 1, OpponentWordings.AnOpponent)]
    public async Task EachOpponentsCreatureGivesOneTokenAndFightsIt()
    {
        using var game = new TestGame(carol: new TestSeat());
        var mine = game.Place(game.Alice, "Grizzly Bears");
        var first = game.Place(game.Bob, "Grizzly Bears");
        var second = game.Place(game.Carol, "Hill Giant");
        var land = game.Place(game.Carol, "Forest");
        var fights = game.Record<KeywordActionEvent>();
        var damage = game.Record<DamageDealtEvent>();
        game.Script(game.Alice).QueueFromPile(second);
        var spell = game.Place(game.Alice, "Ezuri's Predation", ZoneType.Hand);
        game.AddMana(game.Alice, "{5}{G}{G}{G}");
        Assert.True(await game.CastAsync(game.Alice, spell));

        await game.ResolveAsync();

        Assert.Equal(new[] { second, first }, fights.Select(fight => fight.Objects[1]));
        Assert.All(fights, fight => Assert.True(Assert.IsType<Creature>(fight.Objects[0]).IsToken));
        Assert.Equal(4, damage.Count);
        Assert.Equal(ZoneType.Graveyard, first.Zone);
        Assert.Equal(ZoneType.Graveyard, second.Zone);
        Assert.Equal(ZoneType.Battlefield, mine.Zone);
        Assert.Equal(ZoneType.Battlefield, land.Zone);
    }
}
