using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.Families.SecondEffects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
public sealed class GraveyardSourceReturnInAGameTests
{
    // CR 400.7. Losing the object the ability was activated from is final, even if the card returns to the same zone.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [SecondEffectCase]
    public async Task AGraveyardAbilityCannotReturnALaterObject(int seats)
    {
        var seat = new TestSeat(Deck: ["Wastes", "Wastes", "Wastes"]);
        using var game = new TestGame(seat, seat, seats == 4 ? seat : null, dave: seats == 4 ? seat : null);
        var temple = game.Place(game.Alice, "Drownyard Temple", ZoneType.Graveyard);
        var ability = temple.Abilities.OfType<ActivatedAbility>().Single(a => a.ActivatedFrom == ZoneType.Graveyard);
        game.AddMana(game.Alice, "3");
        (await game.ActivateAsync(game.Alice, ability)).Should().BeTrue();

        await ScenarioKit.Cast(game, game.Bob, "Cling to Dust", "B", temple);
        using (game.Game.EnterScope())
            await game.Services.Resolver.ResolveTopAsync(game.Services.Stack, game.Script, game.Context(game.Alice));
        temple.Zone.Should().Be(ZoneType.Exile);
        game.Services.Zones.MoveCard(temple, ZoneType.Exile, ZoneType.Graveyard);
        await game.ResolveAsync();

        temple.Zone.Should().Be(ZoneType.Graveyard);
    }
}
