using Majik.Core.Cards;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests;

public sealed class FiniteDamageShieldBotTests
{
    [Theory]
    [InlineData("Mending Hands", false)]
    [InlineData("Mending Hands", true)]
    [InlineData("Shieldmate's Blessing", false)]
    [InlineData("Shieldmate's Blessing", true)]
    [InlineData("Hold at Bay", false)]
    [InlineData("Hold at Bay", true)]
    public async Task TheBotKeepsTheShieldUntilItCanStopLethalBurn(string name, bool client)
    {
        var seat = new TestSeat(Deck: ["Plains", "Mountain"]);
        using var game = new TestGame(seat with { Life = 3 }, seat, seat, dave: seat, seed: 1);
        var bot = client
            ? (IPlayerAgent)new BotPlayerAgent(game.Alice, new BotConfig("Burn", RandomSeed: 1, PrioritySearchEnabled: false))
            : new HeuristicBotAgent();
        var shield = game.Place(game.Alice, name, ZoneType.Hand);
        var protectsCreature = name == "Hold at Bay";
        var creature = protectsCreature ? (Creature)game.Place(game.Alice, "Grizzly Bears") : null;
        game.SetTurn(game.Bob, turn: 8);
        game.AddMana(game.Alice, protectsCreature ? "CW" : "W");
        Assert.Equal(PriorityAction.Pass, await bot.ChoosePriorityActionAsync(game.Context(game.Alice)));

        var bolt = game.Place(game.Bob, "Lightning Bolt", ZoneType.Hand);
        game.AddMana(game.Bob, "R");
        Assert.True(await game.CastAsync(game.Bob, bolt, (object?)creature ?? game.Alice));
        var response = await bot.ChoosePriorityActionAsync(game.Context(game.Alice));
        Assert.NotEqual(PriorityAction.Pass, response);
        game.SetAgent(game.Alice, bot);
        Assert.True(await game.ActAsync(game.Alice, response));
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, shield.Zone);
        Assert.Equal(3, game.Alice.LifeTotal);
        if (creature is not null) Assert.Equal(ZoneType.Battlefield, creature.Zone);
    }
}
