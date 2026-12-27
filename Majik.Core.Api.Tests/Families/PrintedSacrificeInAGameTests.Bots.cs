using Majik.Bot;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Cards;
using Majik.Core.Players.Agents;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class PrintedSacrificeInAGameTests
{
    [Theory]
    [InlineData(Rite, "Hill Giant", 4, ZoneType.Exile, true)]
    [InlineData(Rite, "Hill Giant", 4, ZoneType.Exile, false)]
    [InlineData("Embrace Oblivion", "Wurmwall Sweeper", 2, ZoneType.Graveyard, true)]
    [InlineData("Embrace Oblivion", "Wurmwall Sweeper", 2, ZoneType.Graveyard, false)]
    public async Task EachBotKeepsItsBestPermanentAndTradesTheToken(
        string spellName, string targetName, int seats, ZoneType destination, bool clientBot)
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        var spell = game.Place(you, spellName, ZoneType.Hand);
        var expensive = game.Place(you, "Darksteel Colossus");
        var target = game.Place(game.Bob, targetName);
        game.SetTurn(you);
        game.Place(you, "Plains");
        game.Place(you, "Swamp");
        IPlayerAgent bot = clientBot
            ? new BotPlayerAgent(you, new BotConfig("Midrange", Strategy: "heuristic", RandomSeed: 183))
            : new HeuristicBotAgent();
        game.SetAgent(you, bot);

        Assert.IsNotType<PriorityAction.CastSpell>(await bot.ChoosePriorityActionAsync(game.Context(you)));
        Assert.Equal(ZoneType.Hand, spell.Zone);
        Assert.Equal(ZoneType.Battlefield, expensive.Zone);

        Permanent token;
        using (game.Game.EnterScope())
            token = TokenFactory.CreateOnBattlefield(new TokenFactory.TokenSpec(1, 1), you, game.Services.Zones);
        var cast = Assert.IsType<PriorityAction.CastSpell>(await bot.ChoosePriorityActionAsync(game.Context(you)));
        Assert.Same(spell, cast.Card);
        Assert.Equal(ZoneType.Battlefield, token.Zone);
        Assert.True(await game.ActAsync(you, cast));
        await game.ResolveAsync();
        Assert.DoesNotContain(token, you.Zones.Battlefield.GetCards());
        Assert.Equal(ZoneType.Battlefield, expensive.Zone);
        Assert.Equal(destination, target.Zone);
    }
}
