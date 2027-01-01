using Majik.Core.Cards;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests;

public sealed class AwakeningCastTests
{
    // CR 603.3. Either spell gives us a 2/1, but only the artifact would give the opponent a 5/3.
    [Theory]
    [InlineData(true, true)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(false, false)]
    public async Task PreferTheEqualCastThatLeavesTheOpponentAsleep(bool client, bool alternative)
    {
        TestSeat Seat() => new(Deck: [.. Enumerable.Repeat("Wastes", 24)]);
        using var game = new TestGame(Seat(), Seat(), playersGame: false);
        var sleeper = (Permanent)game.Place(game.Bob, "Hidden Guerrillas");
        game.Place(game.Alice, "Mountain");
        game.Place(game.Alice, "Mountain");
        var artifact = game.Place(game.Alice, "Alpha Myr", ZoneType.Hand);
        if (alternative) game.Place(game.Alice, "Goblin Piker", ZoneType.Hand);
        game.SetAgent(game.Alice, client ? new BotPlayerAgent(game.Alice, new BotConfig("Default")) : new HeuristicBotAgent());
        await game.RunTurnAsync(game.Alice, 2).WaitAsync(HangGuard.Bound);
        Assert.Equal(alternative ? ZoneType.Hand : ZoneType.Battlefield, artifact.Zone);
        Assert.Equal(!alternative, sleeper.IsEffectivelyCreature());
        Assert.Contains(game.Alice.Zones.Battlefield.CardsView, card => card.Name == (alternative ? "Goblin Piker" : "Alpha Myr"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RemovalTargetsTheEnchantmentThatWillStillBeLegal(bool client)
    {
        TestSeat Seat() => new(Deck: [.. Enumerable.Repeat("Wastes", 24)]);
        using var game = new TestGame(Seat(), Seat(), playersGame: false);
        var sleeper = (Permanent)game.Place(game.Bob, "Veiled Serpent");
        var target = game.Place(game.Bob, "Ghostly Prison");
        game.Place(game.Alice, "Plains");
        game.Place(game.Alice, "Plains");
        game.Place(game.Alice, "Disenchant", ZoneType.Hand);
        game.SetAgent(game.Alice, client ? new BotPlayerAgent(game.Alice, new BotConfig("Default")) : new HeuristicBotAgent());
        await game.RunTurnAsync(game.Alice, 2).WaitAsync(HangGuard.Bound);
        Assert.Equal(ZoneType.Graveyard, target.Zone);
        Assert.True(sleeper.IsEffectivelyCreature());
    }
}
