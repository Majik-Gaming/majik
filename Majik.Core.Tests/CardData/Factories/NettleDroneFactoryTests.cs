using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardData;

public class NettleDroneTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ItsTapDamagesEveryOpponentAndAColorlessCastUntapsIt(int seats)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var drone = Assert.IsType<Creature>(game.Place(game.Alice, "Nettle Drone"));
        Assert.Equal((3, 1), (drone.BasePower, drone.BaseToughness));
        Assert.True(drone.HasSubtype(CardSubtype.Eldrazi));
        Assert.True(drone.HasSubtype(CardSubtype.Drone));
        Assert.Empty(CardColors.GetColors(drone));
        drone.ClearSummoningSickness();
        game.SetTurn(game.Alice);

        Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(drone.Abilities.OfType<ActivatedAbility>())));
        await game.ResolveAsync();
        Assert.True(drone.IsTapped);
        Assert.Equal(20, game.Alice.LifeTotal);
        Assert.All(game.Players.Skip(1), opponent => Assert.Equal(19, opponent.LifeTotal));

        var colored = game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);
        game.AddMana(game.Alice, "1G");
        Assert.True(await game.CastAsync(game.Alice, colored));
        await game.ResolveAsync();
        Assert.True(drone.IsTapped);

        var colorless = game.Place(game.Alice, "Ornithopter", ZoneType.Hand);
        Assert.True(await game.CastAsync(game.Alice, colorless));
        await game.ResolveAsync();
        Assert.False(drone.IsTapped);
    }
}
