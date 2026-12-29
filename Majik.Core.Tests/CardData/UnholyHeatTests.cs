using Majik.Core.Domain.DomainEvents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardData;

public sealed class UnholyHeatTests
{
    [Theory]
    [InlineData(0, "Ancient Brontodon", 2)]
    [InlineData(3, "Ancient Brontodon", 2)]
    [InlineData(4, "Ancient Brontodon", 6)]
    [InlineData(5, "Ancient Brontodon", 6)]
    [InlineData(4, "Karn Liberated", 6)]
    public async Task AnnouncedCreatureOrPlaneswalkerTakesThePrintedDamage(int types, string victim, int damage)
    {
        using var game = new TestGame();
        var graveyard = new[] { "Grizzly Bears", "Opt", "Divination", "Mind Stone", "Glorious Anthem" }.Take(types).ToArray();
        foreach (var card in graveyard.SkipLast(1))
            game.Place(game.Alice, card, ZoneType.Graveyard);
        var target = await game.EnterAsync(game.Bob, victim);
        var spell = game.Place(game.Alice, "Unholy Heat", ZoneType.Hand);
        var hits = game.Record<DamageDealtEvent>();
        game.AddMana(game.Alice, "R");
        Assert.True(await game.CastAsync(game.Alice, spell, target));
        if (graveyard.Length > 0) game.Place(game.Alice, graveyard[^1], ZoneType.Graveyard);
        await game.ResolveAsync();
        var hit = Assert.Single(hits);
        Assert.Same(target, hit.TargetCard);
        Assert.Equal(damage, hit.Amount);
    }
}
