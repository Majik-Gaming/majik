using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The X announced for an activation, dealt to a whole group (CR 107.3a, 602.2b).</summary>
public sealed partial class GroupDamageSentencesInAGameTests
{
    [Theory]
    [InlineData(2, 3)]
    [InlineData(4, 3)]
    [InlineData(2, 0)]
    [InlineData(4, 0)]
    public async Task SilklashSpiderDealsTheAnnouncedXToEveryFlyer(int seats, int x)
    {
        using var game = Table(seats);
        var spider = (Permanent)Generated(game, "Silklash Spider", game.Alice, ZoneType.Battlefield);
        var walking = OneEach(game);
        var flying = OneEach(game, flying: true);
        var hits = game.Record<DamageDealtEvent>();

        game.AddMana(game.Alice, new string('G', x + 2));
        game.Script(game.Alice).QueueX(x);
        Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(spider.Abilities.OfType<ActivatedAbility>())));
        await game.ResolveAsync();

        Assert.Equal(x == 0 ? 0 : seats, hits.Count);
        Assert.All(flying, flyer => Assert.Equal(x, flyer.MarkedDamage));
        Assert.All(walking, walker => Assert.Equal(0, walker.MarkedDamage));
        Assert.Equal(0, spider.MarkedDamage);
    }
}
