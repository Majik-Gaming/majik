using Majik.Core.Cards;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardData;

public class LurkingRoperTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheRoperStaysTappedAtUntapAndUntapsOnlyWhenItsControllerGainsLife(int seats)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(alice: new(Deck: ["Forest"]), bob: new(Deck: ["Forest"]));
        var roper = Assert.IsType<Creature>(game.Place(game.Alice, "Lurking Roper"));
        roper.Tap();
        Assert.Equal((4, 5), (roper.BasePower, roper.BaseToughness));

        await game.RunTurnAsync(game.Alice);
        Assert.True(roper.IsTapped);
        Assert.Empty(game.Bob.Zones.Graveyard.GetCards());

        game.Bob.GainLife(1);
        await game.ResolveAsync();
        Assert.True(roper.IsTapped);

        game.Alice.GainLife(1);
        await game.ResolveAsync();
        Assert.False(roper.IsTapped);
    }
}
