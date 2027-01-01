using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Lists that begin with the players: "they control" and "your opponents control" are the opponents of the
/// ability's controller as the damage is dealt (CR 608.2h).</summary>
public sealed partial class GroupDamageSentencesInAGameTests
{
    [Theory]
    [InlineData("Goblin Chainwhirler", "RRR", 1, true, 2)]
    [InlineData("Goblin Chainwhirler", "RRR", 1, true, 4)]
    [InlineData("End the Festivities", "R", 1, true, 2)]
    [InlineData("End the Festivities", "R", 1, true, 4)]
    [InlineData("Tectonic Hazard", "R", 1, false, 2)]
    [InlineData("Tectonic Hazard", "R", 1, false, 4)]
    [InlineData("Khan, Despot by Design", "RRRRR", 1, false, 2)]
    [InlineData("Khan, Despot by Design", "RRRRR", 1, false, 4)]
    [InlineData("Dagger Caster", "RRRR", 1, false, 2)]
    [InlineData("Dagger Caster", "RRRR", 1, false, 4)]
    public async Task OnlyTheOpponentsAndWhatTheyControlAreHit(
        string name, string mana, int amount, bool planeswalkers, int seats)
    {
        using var game = Table(seats);
        var card = Generated(game, name, game.Alice);
        var own = Sturdy(game, game.Alice, "Own Giant");
        var ownWalker = Walker(game, game.Alice, "Own Walker");
        var opponents = game.Players.Skip(1).ToArray();
        var creatures = opponents.Select(player => Sturdy(game, player, "Fixture " + player.Name)).ToArray();
        var walkers = opponents.Select(player => Walker(game, player, "Walker " + player.Name)).ToArray();
        var hits = game.Record<DamageDealtEvent>();

        game.AddMana(game.Alice, mana);
        Assert.True(await game.CastAsync(game.Alice, card));
        await game.ResolveAsync();

        Assert.Equal((0, 30), (own.MarkedDamage, ownWalker.Counters.Count(CounterType.Loyalty)));
        Assert.Equal(20, game.Alice.LifeTotal);
        Assert.All(opponents, player => Assert.Equal(20 - amount, player.LifeTotal));
        Assert.All(creatures, creature => Assert.Equal(amount, creature.MarkedDamage));
        Assert.All(walkers, walker => Assert.Equal(planeswalkers ? 30 - amount : 30,
            walker.Counters.Count(CounterType.Loyalty)));
        Assert.Equal((planeswalkers ? 3 : 2) * (seats - 1), hits.Count);
        if (card is Permanent permanent)
        {
            Assert.Equal((ZoneType.Battlefield, 0), (permanent.Zone, permanent.MarkedDamage));
            Assert.All(hits, hit => Assert.Same(permanent, hit.SourceCard));
        }
    }
}
