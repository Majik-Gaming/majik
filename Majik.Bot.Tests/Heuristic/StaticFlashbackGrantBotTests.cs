using Majik.Core.Costs;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests.Heuristic;

public sealed class StaticFlashbackGrantBotTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheBotUsesTheGraveyardInstantWhenItHasAWorthwhileTarget(bool clientBot)
    {
        using var game = new TestGame(carol: new(), dave: new());
        var you = game.Alice;
        var foe = game.Carol;
        game.Enter(you, "Lier, Disciple of the Drowned");
        var spell = game.Place(you, "Murder", ZoneType.Graveyard);
        game.Place(you, "Divination", ZoneType.Graveyard);
        for (var i = 0; i < 3; i++) game.Place(you, "Swamp");
        game.SetTurn(foe, StepStateType.End);

        IPlayerAgent bot = clientBot
            ? new BotPlayerAgent(you, new BotConfig("Midrange", Strategy: "heuristic", RandomSeed: 89))
            : new HeuristicBotAgent(new RuntimeFlashbackAltCostProbe());
        Assert.Equal(PriorityAction.Pass, await bot.ChoosePriorityActionAsync(game.Context(you)));

        var target = game.Place(foe, "Hill Giant");
        var cast = Assert.IsType<PriorityAction.CastSpell>(await bot.ChoosePriorityActionAsync(game.Context(you)));
        Assert.Same(spell, cast.Card);
        Assert.IsType<FlashbackAlternativeCost>(cast.AlternativeCost);
        game.Script(you).QueueTargets([target]);
        Assert.True(await game.ActAsync(you, cast));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, target.Zone);
        Assert.Equal(ZoneType.Exile, spell.Zone);
    }
}
