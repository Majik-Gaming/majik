using System.Collections.Immutable;
using Majik.Bot;
using Majik.Bot.Search;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Players.Agents;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class GroupSacrificeBotTests
{
    // CR 102.3, 701.21a. A teammate's loss counts against the cast. A permanent that cannot be sacrificed stays.
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void BotsCountOnlyPermanentsEachSideCanLose(bool search, bool protectedEnemy)
    {
        var teams = ImmutableDictionary<int, int>.Empty.Add(0, 0).Add(1, 1).Add(2, 0).Add(3, 1);
        using var game = new TestGame(carol: new(), dave: new(), seatTeams: teams);
        game.SetTurn(game.Alice);
        ICastJudgingAgent bot = search ? new SearchAgent(game.Alice) : new BotPlayerAgent(game.Alice, new BotConfig("Default"));
        var dust = game.Place(game.Alice, "All Is Dust", ZoneType.Hand);
        var large = (Permanent)game.Place(protectedEnemy ? game.Bob : game.Carol, "Hill Giant");
        if (protectedEnemy)
        {
            game.Services.Effects.Register(RuleEffects.CantBeSacrificed(large, Selector.Source));
            game.Place(game.Alice, "Grizzly Bears");
        }
        game.Place(game.Bob, "Raging Goblin");
        Assert.False(bot.WouldCast(game.Context(game.Alice), dust));

        game.Place(game.Players[3], "Hill Giant");
        Assert.True(bot.WouldCast(game.Context(game.Alice), dust));
    }
}
