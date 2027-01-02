using Majik.Bot;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class SwitchPowerAndToughnessInAGameTests
{
    [Theory, InlineData(false), InlineData(true)]
    public async Task BotsHoldAWastedSwitchThenUseItAsRemoval(bool client)
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: 4);
        var you = game.Alice;
        game.SetTurn(you);
        var spell = game.Place(you, "About Face", ZoneType.Hand);
        var foe = (Permanent)game.Place(game.Bob, "Horned Turtle");
        var friend = (Permanent)game.Place(you, "Horned Turtle");
        friend.MarkDamage(2);
        game.AddMana(you, "R");
        IPlayerAgent bot = client ? BotSeat.Create(you, "Midrange", seed: 7650, strategy: "heuristic") : new HeuristicBotAgent();
        game.SetAgent(you, bot);

        Assert.IsType<PriorityAction.PassAction>(await bot.ChoosePriorityActionAsync(game.Context(you)));
        foe.MarkDamage(2);
        var action = Assert.IsType<PriorityAction.CastSpell>(await bot.ChoosePriorityActionAsync(game.Context(you)));
        Assert.Same(spell, action.Card);
        Assert.True(await game.ActAsync(you, action));
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, foe.Zone);
        Assert.Equal(ZoneType.Battlefield, friend.Zone);
    }

    [Theory, InlineData(false), InlineData(true)]
    public async Task BotsTakeANeutralCantrip(bool client)
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: 4);
        var you = game.Alice;
        game.SetTurn(you);
        var spell = game.Place(you, "Twisted Image", ZoneType.Hand);
        var bear = (Permanent)game.Place(you, "Grizzly Bears");
        game.Place(game.Bob, "Horned Turtle");
        var draws = game.Record<CardDrawnEvent>();
        game.AddMana(you, "U");
        IPlayerAgent bot = client ? BotSeat.Create(you, "Midrange", seed: 7650, strategy: "heuristic") : new HeuristicBotAgent();
        game.SetAgent(you, bot);

        var action = Assert.IsType<PriorityAction.CastSpell>(await bot.ChoosePriorityActionAsync(game.Context(you)));
        Assert.Same(spell, action.Card);
        Assert.True(await game.ActAsync(you, action));
        await game.ResolveAsync();

        Assert.Same(you, Assert.Single(draws).Player);
        Assert.Equal((2, 2), Pair(bear));
    }
}
