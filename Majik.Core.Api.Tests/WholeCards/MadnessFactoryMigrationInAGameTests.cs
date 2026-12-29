using Majik.Core.Cards;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.WholeCards;

public sealed class MadnessFactoryMigrationInAGameTests
{
    // CR 608.2b — once its sole target leaves, the spell resolves no damage.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AlchemistsGreetingDoesNotDamageItsDepartedTarget(int seats)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var card = game.Place(game.Alice, "Alchemist's Greeting", ZoneType.Hand);
        var target = (Creature)game.Place(game.Bob, "Craw Wurm");
        game.SetTurn(game.Alice, StepStateType.PreCombatMain);
        game.AddMana(game.Alice, "4R");

        Assert.True(await game.CastAsync(game.Alice, card, target));
        game.Leave(target, ZoneType.Exile);
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Exile, target.Zone);
        Assert.Equal(0, target.Damage);
        Assert.Equal(20, game.Bob.LifeTotal);
        Assert.Equal(ZoneType.Graveyard, card.Zone);
    }
}
