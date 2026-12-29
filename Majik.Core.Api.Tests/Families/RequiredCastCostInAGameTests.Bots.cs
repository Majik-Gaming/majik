using Majik.Bot;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Cards;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using StackSpell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class RequiredCastCostInAGameTests
{
    /// <summary>A sorcery that only shrinks was read as help for the bot's own attacker.</summary>
    [Theory]
    [InlineData("Weigh Down", false)]
    [InlineData("Weigh Down", true)]
    [InlineData("Crippling Fatigue", false)]
    [InlineData("Crippling Fatigue", true)]
    public async Task BotsShrinkAnotherPlayersCreatureNotTheirOwn(string name, bool client)
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: 4);
        var you = game.Alice;
        game.Place(you, "Stitched Drake");
        game.Place(game.Bob, "Stitched Drake");
        game.Place(game.Players[2], "Savannah Lions");
        game.Place(you, "Grizzly Bears", ZoneType.Graveyard);
        for (var i = 0; i < 3; i++) game.Place(you, "Swamp");
        game.Place(you, name, ZoneType.Hand);
        var cast = Assert.IsType<PriorityAction.CastSpell>(await Asked(game, client).ChoosePriorityActionAsync(game.Context(you)));
        await game.ActAsync(you, cast);
        var target = Assert.IsAssignableFrom<Permanent>(Assert.Single(Assert.IsType<StackSpell>(game.Services.Stack.Top).ChosenTargets));
        Assert.NotSame(you, target.Controller);
    }

    /// <summary>CR 509.1a: creatures tapped for the price can't block before they untap.</summary>
    [Theory]
    [InlineData(20, false, true)]
    [InlineData(20, true, true)]
    [InlineData(3, false, false)]
    [InlineData(3, true, false)]
    public async Task BotsKeepTheBlockersThatStopALethalAttack(int life, bool client, bool casts)
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: 4);
        var you = game.Alice;
        for (var i = 0; i < 4; i++) game.Place(you, "Grizzly Bears");
        game.Place(you, "Island");
        game.Place(game.Players[^1], "Hill Giant");
        var card = game.Place(you, "Shared Discovery", ZoneType.Hand);
        you.LifeTotal = life;
        Assert.Single(Offers(game, card));
        var act = await Asked(game, client).ChoosePriorityActionAsync(game.Context(you));
        Assert.Equal(casts, act is PriorityAction.CastSpell);
    }

    private static IPlayerAgent Asked(TestGame game, bool client)
    {
        IPlayerAgent bot = client
            ? new BotPlayerAgent(game.Alice, new BotConfig("Default", Strategy: "heuristic", RandomSeed: 3))
            : new HeuristicBotAgent();
        game.SetAgent(game.Alice, bot);
        return bot;
    }
}
