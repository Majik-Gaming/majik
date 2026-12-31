using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Primitives;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class WatchedDepartureThreeSeatTests
{
    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [ThreeSeatCase("Assault Intercessor", 2, OpponentWordings.AnOpponent, "Grizzly Bears", 2)]
    [ThreeSeatCase("Grim Feast", 2, OpponentWordings.AnOpponent, "Grizzly Bears", 2)]
    [ThreeSeatCase("Viridian Revel", 1, OpponentWordings.AnOpponent, "Sol Ring", 0)]
    public async Task EitherOpponentCanCauseTheDepartureTrigger(string name, string witness, int amount)
    {
        using var game = new TestGame(carol: new());
        game.Place(game.Alice, name);
        var draw = name == "Viridian Revel";
        var drain = name == "Assault Intercessor";
        for (var i = 0; i < game.Players.Count; i++)
        {
            var seat = game.Players[i];
            if (draw && seat != game.Alice)
            {
                game.Place(game.Alice, "Forest", ZoneType.Library);
                game.Script(game.Alice).QueueYesNo(true);
            }
            game.Leave(game.Place(seat, witness), ZoneType.Graveyard);
            await game.ResolveAsync();
            Assert.Equal(draw ? i : 0, game.Alice.Zones.Hand.Count);
            Assert.Equal(20 + (drain ? 0 : i * amount), game.Alice.LifeTotal);
            Assert.Equal(20 - (drain && i >= 1 ? amount : 0), game.Bob.LifeTotal);
            Assert.Equal(20 - (drain && i == 2 ? amount : 0), game.Carol.LifeTotal);
        }
    }

    [Fact]
    [ThreeSeatProof("South Wind Avatar", 3, OpponentWordings.EachOpponent)]
    public async Task SouthWindAvatarDrainsBothOpponents()
    {
        using var game = new TestGame(carol: new());
        game.Place(game.Alice, "South Wind Avatar");
        using (game.Game.EnterScope()) Fx.GainLife(game.Alice, 3);
        await game.ResolveAsync();
        Assert.Equal([23, 19, 19], game.Players.Select(seat => seat.LifeTotal));
    }

    [Fact]
    [ThreeSeatProof("Village Pillagers", 2, OpponentWordings.AnOpponent)]
    [ThreeSeatProof("Village Pillagers", 3, OpponentWordings.AnOpponent)]
    public async Task VillagePillagersHitsBothOpponentsAndRewardsTheirMarkedDeaths()
    {
        using var game = new TestGame(carol: new());
        var bears = game.Players.Select(seat => (Permanent)game.Place(seat, "Grizzly Bears")).ToArray();
        var damage = game.Record<DamageDealtEvent>();
        await game.EnterAsync(game.Alice, "Village Pillagers");
        await game.ResolveAsync();
        Assert.Equal([0, 1, 1], bears.Select(bear => bear.Counters.Count(CounterType.MinusOneMinusOne)));
        Assert.Equal(2, damage.Count);

        foreach (var bear in bears) game.Leave(bear, ZoneType.Graveyard);
        await game.ResolveAsync();
        var treasures = game.Alice.Zones.Battlefield.GetCards().OfType<Permanent>()
            .Where(card => card.IsToken && card.HasSubtype(CardSubtype.Treasure)).ToArray();
        Assert.Equal(2, treasures.Length);
        Assert.All(treasures, treasure => Assert.True(treasure.IsTapped));
    }
}
