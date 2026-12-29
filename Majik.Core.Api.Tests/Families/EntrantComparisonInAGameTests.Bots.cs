using Majik.Bot;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Players.Agents.BotPolicies;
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
        game.Place(game.Alice, "Island");
        game.Place(game.Alice, "Forest");
        game.Place(game.Alice, "Wastes");
        game.Place(game.Alice, "Wastes");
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

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AWaitingGrowthTriggerMakesTheEntrantWorthShrinking(bool client)
    {
        using var game = new TestGame();
        var watcher = CardDefinition.Creature("Fixture Evolve Watcher", "", 4, 4).WithKeyword("Evolve").Build();
        var source = (Permanent)game.Place(game.Alice, (Card)DefinitionBuild.Build(watcher, game.Alice));
        game.Place(game.Alice, "Ancient Brass Dragon");
        game.Place(game.Bob, "Swamp");
        var shrink = game.Place(game.Bob, "Disfigure", ZoneType.Hand);
        game.SetTurn(game.Alice);
        game.AddMana(game.Bob, "{B}");
        var bot = GrowthBot(game.Bob, client);
        Assert.IsType<PriorityAction.PassAction>(await bot.ChoosePriorityActionAsync(game.Context(game.Bob)));

        var entrant = (Permanent)game.Enter(game.Alice, "Colossal Dreadmaw");
        game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
        var cast = Assert.IsType<PriorityAction.CastSpell>(await bot.ChoosePriorityActionAsync(game.Context(game.Bob)));
        Assert.Same(shrink, cast.Card);
        game.Script(game.Bob).OtherTargets = request => bot.ChooseTargetsAsync(game.Context(game.Bob), request).GetAwaiter().GetResult();
        Assert.True(await game.ActAsync(game.Bob, cast));
        await game.ResolveAsync();

        Assert.Equal(4, entrant.CurrentCreatureBody().Power);
        Assert.Equal(4, entrant.CurrentCreatureBody().Toughness);
        Assert.Equal(0, Counters(source));
    }

    // CR 603.4. "-2/-0" for every creature shrinks the source with the entrant, so it stops nothing.
    [Fact]
    public void AShrinkForEveryCreatureIsNoAnswerToAWaitingGrowthTrigger()
    {
        using var game = new TestGame();
        AnOpponentsGrowthWaits(game, client: false, "Marsh Gas");
        var gas = Assert.Single(game.Bob.Zones.Hand.CardsView);
        var context = game.Context(game.Bob);
        Assert.True(TurnChangePolicy.HoldsSpell(context.SpellDefinitions!.Invoke(gas, game.Bob), gas, game.Bob, context));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OneShrinkThatWaitsIsEnoughToStopTheGrowth(bool client)
    {
        using var game = new TestGame();
        var bot = AnOpponentsGrowthWaits(game, client, "Disfigure", "Disfigure");
        var cast = Assert.IsType<PriorityAction.CastSpell>(await bot.ChoosePriorityActionAsync(game.Context(game.Bob)));
        Assert.True(await game.ActAsync(game.Bob, cast));
        Assert.Equal(2, game.Services.Stack.Count);
        Assert.IsType<PriorityAction.PassAction>(await bot.ChoosePriorityActionAsync(game.Context(game.Bob)));
    }

    [Fact]
    public async Task TheClientBotDoesNotSpendAShrinkThatCanKillOnACounter()
    {
        using var game = new TestGame();
        var victim = game.Place(game.Alice, "Grizzly Bears");
        var bot = AnOpponentsGrowthWaits(game, client: true, "Disfigure");
        var cast = Assert.IsType<PriorityAction.CastSpell>(await bot.ChoosePriorityActionAsync(game.Context(game.Bob)));
        Assert.True(await game.ActAsync(game.Bob, cast));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, victim.Zone);
    }

    [Fact]
    public void WithoutAGrowingCreatureTheCastOrderIsAskedForNothing()
    {
        using var game = new TestGame();
        for (var i = 0; i < 20; i++) game.Place(game.Alice, "Serra Angel");
        var first = game.Place(game.Alice, "Merfolk Looter", ZoneType.Hand);
        var next = game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);
        game.SetTurn(game.Alice);
        var context = game.Context(game.Alice);
        var rule = new EntrantGrowthSetup();

        var bytes = AllocationMeasurement.MeasureBytes(() =>
        {
            for (var i = 0; i < 1_000; i++) Assert.False(rule.Prefers(context, new(first, null), new(next, null)));
        }).RequireClean();

        Assert.Equal(0, bytes);
    }

    // Alice's 4/4 has evolve and a 6/6 has entered under her control; the shrinks are in Bob's hand.
    private static IPlayerAgent AnOpponentsGrowthWaits(TestGame game, bool client, params string[] shrinks)
    {
        var watcher = CardDefinition.Creature("Fixture Evolve Watcher", "", 4, 4).WithKeyword("Evolve").Build();
        game.Place(game.Alice, (Card)DefinitionBuild.Build(watcher, game.Alice));
        foreach (var shrink in shrinks)
        {
            game.Place(game.Bob, "Swamp");
            game.Place(game.Bob, shrink, ZoneType.Hand);
            game.AddMana(game.Bob, "{B}");
        }
        game.SetTurn(game.Alice);
        game.Enter(game.Alice, "Colossal Dreadmaw");
        game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
        var bot = GrowthBot(game.Bob, client);
        game.Script(game.Bob).OtherTargets = request => bot.ChooseTargetsAsync(game.Context(game.Bob), request).GetAwaiter().GetResult();
        return bot;
    }

    private static IPlayerAgent GrowthBot(Player player, bool client) => client
        ? new BotPlayerAgent(player, new BotConfig("Default", Strategy: "heuristic", RandomSeed: 26))
        : new HeuristicBotAgent();
}
