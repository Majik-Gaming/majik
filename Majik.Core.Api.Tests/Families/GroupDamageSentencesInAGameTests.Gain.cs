using Majik.Core.Counters;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>"Deals N damage to each opponent and you gain N life" (CR 608.2c): the life is the printed number.</summary>
public sealed partial class GroupDamageSentencesInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task BoomerangBurnsEveryOpponentAndGainsOnce(int seats)
    {
        using var game = Table(seats);
        var boomerang = Attacker(game, "Boomerang, Blade Flinger");
        var foe = game.Players[^1];
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(boomerang, foe)]));
        var hits = game.Record<DamageDealtEvent>();

        await game.RunTurnAsync(game.Alice);

        Assert.Equal(21, game.Alice.LifeTotal);
        Assert.Equal(seats - 1, hits.Count);
        Assert.All(game.Players.Skip(1), player =>
            Assert.Equal(1, hits.Where(hit => hit.TargetPlayer == player).Sum(hit => hit.Amount)));
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, false)]
    [InlineData(2, true)]
    [InlineData(4, true)]
    public async Task ExtendedAbsenceExilesAndThenDrains(int seats, bool gone)
    {
        using var game = Table(seats);
        var spell = Generated(game, "Extended Absence", game.Alice);
        var creature = Sturdy(game, game.Bob);

        game.AddMana(game.Alice, "BBBB");
        Assert.True(await game.CastAsync(game.Alice, spell, creature));
        if (gone) game.Leave(creature, ZoneType.Graveyard);
        await game.ResolveAsync();

        // CR 608.2b: with the only target gone nothing of the spell happens.
        Assert.Equal(gone ? ZoneType.Graveyard : ZoneType.Exile, creature.Zone);
        Assert.Equal(gone ? 20 : 21, game.Alice.LifeTotal);
        Assert.All(game.Players.Skip(1), player => Assert.Equal(gone ? 20 : 19, player.LifeTotal));
    }
}
