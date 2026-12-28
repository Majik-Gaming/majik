using Majik.Bot;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class EntrantComparisonInAGameTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheBotCanGrowAnExistingCreatureTwiceByCastingTheSmallerCreatureFirst(bool client)
    {
        using var game = new TestGame();
        var raptor = (Permanent)game.Place(game.Alice, "Cloudfin Raptor");
        var bears = game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);
        var looter = game.Place(game.Alice, "Merfolk Looter", ZoneType.Hand);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "{U}{G}{C}{C}");

        var bot = GrowthBot(game.Alice, client);
        var first = Assert.IsType<PriorityAction.CastSpell>(await bot.ChoosePriorityActionAsync(game.Context(game.Alice)));
        Assert.Same(looter, first.Card);
        Assert.True(await game.ActAsync(game.Alice, first));
        await game.ResolveAsync();

        var second = Assert.IsType<PriorityAction.CastSpell>(await bot.ChoosePriorityActionAsync(game.Context(game.Alice)));
        Assert.Same(bears, second.Card);
        Assert.True(await game.ActAsync(game.Alice, second));
        await game.ResolveAsync();
        Assert.Equal(2, Counters(raptor));
    }

    private static IPlayerAgent GrowthBot(Player player, bool client) => client
        ? new BotPlayerAgent(player, new BotConfig("Default", Strategy: "heuristic", RandomSeed: 26))
        : new HeuristicBotAgent();
}
