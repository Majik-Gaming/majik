using Majik.Core.CardData;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class SecondDrawThreeSeatTests
{
    [Fact]
    [ThreeSeatProof("Kang, Temporal Tyrant", 2, OpponentWordings.EachOpponent)]
    public async Task KangDrainsBothOpponentsOnItsControllersSecondDraw()
    {
        using var game = new TestGame(new(Deck: ["Island", "Island", "Island", "Island"]),
            new(Deck: ["Island", "Island"]), new());
        game.Place(game.Alice, "Kang, Temporal Tyrant");

        game.SetTurn(game.Bob);
        await DrawTwo(game.Bob);
        Assert.Equal((20, 20, 20), Lives());

        game.SetTurn(game.Alice, turn: 2);
        await DrawTwo(game.Alice);
        Assert.Equal((21, 19, 19), Lives());
        await DrawTwo(game.Alice);
        Assert.Equal((21, 19, 19), Lives());

        async Task DrawTwo(Player player)
        {
            game.AddMana(player, "2U");
            Assert.True(await game.CastAsync(player, game.Place(player, "Divination", ZoneType.Hand)));
            await game.ResolveAsync();
        }

        (int, int, int) Lives() => (game.Alice.LifeTotal, game.Bob.LifeTotal, game.Carol.LifeTotal);
    }
}
