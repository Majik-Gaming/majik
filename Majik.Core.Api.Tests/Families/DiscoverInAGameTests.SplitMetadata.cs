using Majik.Core.Domain.DomainEvents;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class DiscoverInAGameTests
{
    [Theory]
    [InlineData("Expansion // Explosion")]
    [InlineData("Breaking // Entering")]
    [InlineData("Commit // Memory")]
    public async Task SplitMetadataDoesNotGiveDiscoverAnUnsupportedCast(string name)
    {
        var table = Position(name, 10, bob: [Anthem]);
        using var game = table.Facade;
        var casts = new List<SpellCastEvent>();
        game.EventBus.Subscribe<SpellCastEvent>(casts.Add);

        await Play(table);

        Assert.DoesNotContain(table.Prompts, p => CastOffer(p, name));
        Assert.Equal(Source, Assert.Single(casts).Spell.Card.Name);
        Assert.Contains(table.Alice.Zones.Hand.GetCards(), card => card.Name == name && CardNames.Of(card).Count == 2);
        Assert.Empty(table.Alice.Zones.Exile.GetCards());
    }
}
