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
    [InlineData(true)]
    [InlineData(false)]
    public async Task EachBotKeepsItsBestPermanentAndTradesTheToken(bool clientBot)
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: 4);
        var you = game.Alice;
        var rite = game.Place(you, Rite, ZoneType.Hand);
        var expensive = game.Place(you, "Darksteel Colossus");
        var target = (Permanent)game.Place(game.Bob, "Hill Giant");
        game.SetTurn(you);
        game.Place(you, "Plains");
        game.Place(you, "Swamp");
        IPlayerAgent bot = clientBot
            ? new BotPlayerAgent(you, new BotConfig("Midrange", Strategy: "heuristic", RandomSeed: 183))
            : new HeuristicBotAgent();
        game.SetAgent(you, bot);

        Assert.IsNotType<PriorityAction.CastSpell>(await bot.ChoosePriorityActionAsync(game.Context(you)));
        Assert.Equal(ZoneType.Hand, rite.Zone);
        Assert.Equal(ZoneType.Battlefield, expensive.Zone);

        Permanent token;
        var template = (Permanent)game.Place(game.Bob, "Memnite");
        using (game.Game.EnterScope())
            token = Assert.Single(TokenFactory.CreateCopies(template, you, 1, game.Services.Zones));
        var cast = Assert.IsType<PriorityAction.CastSpell>(await bot.ChoosePriorityActionAsync(game.Context(you)));
        Assert.Same(rite, cast.Card);
        Assert.Equal(ZoneType.Battlefield, token.Zone);
        Assert.True(await game.ActAsync(you, cast));
        await game.ResolveAsync();
        Assert.DoesNotContain(token, you.Zones.Battlefield.GetCards());
        Assert.Equal(ZoneType.Battlefield, expensive.Zone);
        Assert.Equal(ZoneType.Exile, target.Zone);
    }
}
