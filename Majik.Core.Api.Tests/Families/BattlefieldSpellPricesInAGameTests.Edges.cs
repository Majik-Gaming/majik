using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Players.Agents;
using Majik.Core.Players.Agents.BotPolicies;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class BattlefieldSpellPricesInAGameTests
{
    [Fact]
    public void OnlyTheCastersOwnGraveyardIsYourGraveyard()
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: 4);
        var you = game.Alice;
        game.Place(you, "Patrician Geist");
        var yours = game.Place(you, "Grizzly Bears", ZoneType.Graveyard);
        var theirs = game.Place(game.Bob, "Grizzly Bears", ZoneType.Graveyard);

        Assert.Equal("{G}", CostReduction.TotalCost(yours, you, game.Players).ToBraceString());
        Assert.Equal("{1}{G}", CostReduction.TotalCost(theirs, you, game.Players).ToBraceString());
    }

    // The discount is more than the fixed part of the cost, so it pays for some of the X.
    [Theory]
    [InlineData("Krosan Drover", "Endless One", 4, 6)]
    [InlineData("Krosan Drover", "Ivy Elemental", 4, 5)]
    [InlineData("It That Heralds the End", "Endless One", 6, 7)]
    [InlineData("It That Heralds the End", "Endless One", 5, 5)]
    [InlineData("Stone Calendar", "Endless One", 4, 5)]
    public async Task TheLargestXCountsWhatTheDiscountPays(string source, string spell, int lands, int largest)
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: 4);
        var you = game.Alice;
        game.Place(you, source);
        for (var i = 0; i < lands; i++) game.Place(you, "Forest");
        var card = game.Place(you, spell, ZoneType.Hand);

        Assert.Equal(largest, EngineXChoice.LargestX(game.Context(you), card, null));
        game.Script(you).QueueX(largest);
        game.AddMana(you, spell == "Ivy Elemental" ? $"{{{lands - 1}}}{{G}}" : $"{{{lands}}}");
        Assert.True(await game.CastAsync(you, card));
        Assert.True(you.ManaPool.IsEmpty);
        await game.ResolveAsync();
        Assert.Equal(largest, ((Permanent)card).Counters.Count(CounterType.PlusOnePlusOne));
    }

    // CR 107.4f, 118.7c, 601.2b: paid with mana, the symbol is what the discount takes; paid with life, nothing is left of
    // its color and this discount takes no other mana.
    [Theory]
    [InlineData("Edgewalker", "{2}", 0, 1, "{2}", 20)]
    [InlineData("Edgewalker", "{2}", 1, 1, "{2}", 18)]
    [InlineData("Alabaster Leech", "{2}{W}{W}", 0, 0, "{2}{W}{W}", 20)]
    [InlineData("Alabaster Leech", "{2}{W}", 0, 0, "{2}{W}", 18)]
    public async Task APhyrexianSymbolIsPaidWithManaOrLife(string source, string mana, int pick, int prompts, string paid, int life)
    {
        const string name = "Porcelain Legionnaire";
        var cleric = CardDefinition.Creature(name, "{2}{W/P}", 3, 1).WithType(CardType.Artifact).WithSubtypes(CardSubtype.Cleric);
        using var game = new TestGame(new TestSeat(), new TestSeat(), new TestSeat(), dave: new TestSeat(),
            definitions: new Dictionary<string, CardDefinition> { [name] = cleric });
        var you = game.Alice;
        game.Place(you, source);
        var card = game.Place(you, name, ZoneType.Hand);
        var asked = 0;
        game.AddMana(you, mana);
        game.Script(you).QueueChoice(candidates => { asked++; return [candidates[pick]]; });

        Assert.True(await game.CastAsync(you, card));
        Assert.Equal(prompts, asked);
        Assert.True(you.ManaPool.IsEmpty, paid);
        Assert.Equal(life, you.LifeTotal);
    }

    // The bots know how many cards an opponent holds (CR 402.3), not which.
    [Theory]
    [InlineData("Thalia, Guardian of Thraben", "Lightning Bolt", 1, 0, null, false)]
    [InlineData("Thalia, Guardian of Thraben", "Lightning Bolt", 5, 0, null, true)]
    [InlineData("Thalia, Guardian of Thraben", "Lightning Bolt", 5, 3, null, false)]
    [InlineData("Ruby Leech", "Lightning Bolt", 2, 7, null, false)]
    [InlineData("Ruby Leech", "Lightning Bolt", 4, 7, null, true)]
    [InlineData("Chill", "Lightning Bolt", 1, 7, null, true)]
    [InlineData("Chill", "Lightning Bolt", 1, 7, "Goblin Piker", false)]
    [InlineData("Chill", "Divination", 5, 0, null, false)]
    [InlineData("Thalia, the Survivor", "Lightning Bolt", 5, 0, null, false)]
    public void ATaxWaitsOnlyWhileItCostsTheBotMoreThanTheOthers(
        string source, string own, int count, int unseen, string? shown, bool held)
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: 4);
        var you = game.Alice;
        var tax = game.Place(you, source, ZoneType.Hand);
        for (var i = 0; i < count; i++) game.Place(you, own, ZoneType.Hand);
        foreach (var foe in game.Players.Where(player => player != you))
            for (var i = 0; i < unseen; i++) game.Place(foe, "Memnite", ZoneType.Hand);
        if (shown is not null) game.Place(game.Bob, shown);
        var question = new CastHoldQuestion(game.Context(you), you, tax, null);

        Assert.Equal(held, new StaticSpellPrice().Holds(ref question));
    }
}
