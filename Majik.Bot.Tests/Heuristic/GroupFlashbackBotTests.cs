using Majik.Core.Costs;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests.Heuristic;

public sealed class GroupFlashbackBotTests
{
    [Theory]
    [InlineData(false, "empty")]
    [InlineData(true, "empty")]
    [InlineData(false, "no-target")]
    [InlineData(true, "no-target")]
    [InlineData(false, "spent")]
    [InlineData(true, "spent")]
    [InlineData(false, "live")]
    [InlineData(true, "live")]
    [InlineData(false, "printed")]
    [InlineData(true, "printed")]
    [InlineData(false, "useful")]
    [InlineData(true, "useful")]
    public async Task TheBotPaysForTheGrantOnlyWhenItOpensACast(bool clientBot, string position)
    {
        using var game = new TestGame(carol: new(), dave: new());
        var you = game.Alice;
        var past = game.Place(you, "Past in Flames", ZoneType.Hand);
        var spell = position == "printed" ? "Think Twice" : "Flame Slash";
        var removal = position == "empty" ? null : game.Place(you, spell, ZoneType.Graveyard);
        var target = position == "no-target" ? null : game.Place(game.Carol, "Hill Giant");
        for (var i = 0; i < 4; i++) game.Place(you, "Mountain");
        if (position != "spent")
            game.Place(you, "Mountain");
        if (position == "printed") game.Place(you, "Island");
        if (position == "live") game.Enter(you, "Lier, Disciple of the Drowned");
        IPlayerAgent bot = clientBot
            ? new BotPlayerAgent(you, new BotConfig("Midrange", Strategy: "heuristic", RandomSeed: 89))
            : new HeuristicBotAgent(new RuntimeFlashbackAltCostProbe());

        var action = await bot.ChoosePriorityActionAsync(game.Context(you));
        if (position != "useful")
        {
            Assert.False(action is PriorityAction.CastSpell cast && ReferenceEquals(cast.Card, past));
            if (removal is not null) Assert.False(removal.RuntimeFlashbackChargesItsManaCost);
            return;
        }

        var grant = Assert.IsType<PriorityAction.CastSpell>(action);
        Assert.Same(past, grant.Card);
        Assert.False(removal!.RuntimeFlashbackChargesItsManaCost);
        Assert.True(await game.ActAsync(you, grant));
        await game.ResolveAsync();

        var flashback = Assert.IsType<PriorityAction.CastSpell>(await bot.ChoosePriorityActionAsync(game.Context(you)));
        Assert.Same(removal, flashback.Card);
        Assert.IsType<FlashbackAlternativeCost>(flashback.AlternativeCost);
        game.Script(you).QueueTargets([target!]);
        Assert.True(await game.ActAsync(you, flashback));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, target!.Zone);
        Assert.Equal(ZoneType.Exile, removal.Zone);
    }
}
