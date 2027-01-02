using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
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
    [ThreeSeatProof("Hawkeye, Avenging Archer", 2, OpponentWordings.AnOpponent)]
    public async Task HawkeyeDrawsForEitherOpponentsCreatureHeDamaged()
    {
        using var game = new TestGame(alice: new(Deck: ["Forest", "Island", "Mountain"]), carol: new());
        var hawkeye = (Permanent)game.Place(game.Alice, "Hawkeye, Avenging Archer");
        var ping = Assert.Single(hawkeye.Abilities.OfType<ActivatedAbility>(),
            ability => ability.Definition is ActivatedAbilityDef { Effect: EffectDef.DealDamage });

        var unmarked = game.Place(game.Bob, "Grizzly Bears");
        game.Leave(unmarked, ZoneType.Graveyard);
        Assert.Equal(0, game.Services.Triggers.PendingCount);
        var draws = game.Alice.Zones.Hand.Count;
        foreach (var seat in game.Players)
        {
            if (hawkeye.IsTapped) hawkeye.Untap();
            var bear = (Permanent)game.Place(seat, "Grizzly Bears");
            Assert.True(await game.ActivateAsync(game.Alice, ping, bear));
            await game.ResolveAsync();
            Assert.Equal(1, bear.MarkedDamage);
            game.Leave(bear, ZoneType.Graveyard);
            var opponent = seat != game.Alice;
            Assert.Equal(opponent ? 1 : 0, game.Services.Triggers.PendingCount);
            if (opponent) draws++;
            await game.ResolveAsync();
            Assert.Equal(draws, game.Alice.Zones.Hand.Count);
        }
        Assert.Empty(game.Bob.Zones.Hand.GetCards());
        Assert.Empty(game.Carol.Zones.Hand.GetCards());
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
