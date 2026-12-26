using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests;

public sealed class BotStationActivationGamesTests
{
    [Theory]
    [InlineData(7, 3)]
    [InlineData(8, 0)]
    public async Task TheBotCanPumpAStationedCrusherForLethalDamage(int charge, int lifeAfter)
    {
        using var game = new TestGame(new(Deck: ["Wastes", "Wastes", "Wastes"]));
        game.SetAgent(game.Alice, BotSeat.Create(game.Alice, "Burn", 722, "heuristic"));
        game.Bob.LoseLife(17);
        game.Place(game.Alice, "Mountain");
        game.Place(game.Alice, "Mountain");
        var ship = (Permanent)game.Place(game.Alice, "Debris Field Crusher");
        ship.Counters.Add(CounterType.Charge, charge);
        ship.ClearSummoningSickness();

        await game.RunTurnAsync(game.Alice);

        Assert.Equal(lifeAfter, game.Bob.LifeTotal);
    }
}
