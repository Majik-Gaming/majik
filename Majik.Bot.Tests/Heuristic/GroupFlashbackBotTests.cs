using Majik.Core.Costs;
using Majik.Core.Players;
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
        var bot = BotFor(you, clientBot);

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

    [Theory]
    [InlineData(false, 0, false)]
    [InlineData(true, 0, false)]
    [InlineData(false, 6, false)]
    [InlineData(true, 6, false)]
    [InlineData(false, 7, true)]
    [InlineData(true, 7, true)]
    public async Task TheBotReservesFiveDrawsForAnExilePlayFollowUp(bool clientBot, int library, bool casts)
    {
        using var game = new TestGame(alice: new TestSeat(Deck: [.. Enumerable.Repeat("Mountain", library)]));
        var you = game.Alice;
        var past = game.Place(you, "Past in Flames", ZoneType.Hand);
        var wrenn = game.Place(you, "Wrenn's Resolve", ZoneType.Graveyard);
        for (var i = 0; i < 6; i++) game.Place(you, "Mountain");
        var bot = BotFor(you, clientBot);

        var grant = await bot.ChoosePriorityActionAsync(game.Context(you));
        Assert.Equal(casts, grant is PriorityAction.CastSpell { Card: var spell } && ReferenceEquals(past, spell));
        // A player can cast the grant even with too few cards to spare. Ask the bot again after it resolves.
        Assert.True(await game.CastAsync(you, past));
        await game.ResolveAsync();
        var followUp = await bot.ChoosePriorityActionAsync(game.Context(you));
        if (!casts)
        {
            Assert.False(followUp is PriorityAction.CastSpell { Card: var empty } && ReferenceEquals(wrenn, empty));
            return;
        }

        var cast = Assert.IsType<PriorityAction.CastSpell>(followUp);
        Assert.Same(wrenn, cast.Card);
        Assert.True(await game.ActAsync(you, cast));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Exile, wrenn.Zone);
        Assert.Contains(you.Zones.Exile.CardsView, card => card.Name == "Mountain");
    }

    private static IPlayerAgent BotFor(Player player, bool clientBot) => clientBot
        ? new BotPlayerAgent(player, new BotConfig("Midrange", Strategy: "heuristic", RandomSeed: 89))
        : new HeuristicBotAgent(new RuntimeFlashbackAltCostProbe());
}
