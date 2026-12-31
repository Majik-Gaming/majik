using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Counters;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Zones;
using Majik.TestSupport;
using StackSpell = Majik.Core.Spells.Spell;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>A required "or" price beside a tax, a free cast, a copy, a counter replacement and a bot that looks on.</summary>
public sealed class ChooseCastPriceInteractionsInAGameTests
{
    // CR 601.2b, 601.2c: the way to pay is announced, then the target. CR 601.2f: the tax joins whichever way was chosen.
    [Theory]
    [InlineData(6, false)]
    [InlineData(7, true)]
    public async Task ATaxDecidesWhetherTheManaIsOfferedAndTheTargetComesAfterTheChoice(int mana, bool offered)
    {
        using var game = new TestGame(carol: new(), dave: new());
        game.Place(game.Bob, "Thalia, Guardian of Thraben");
        var axe = game.Place(game.Alice, "Lightning Axe", ZoneType.Hand);
        var spare = game.Place(game.Alice, "Mountain", ZoneType.Hand);
        var target = game.Place(game.Bob, "Grizzly Bears");
        game.AddMana(game.Alice, new string('R', mana));
        var asked = Answer(game, game.Alice, options => options.Single(option => option.IsMana));
        game.Script(game.Alice).QueueTargetChoice(_ => { asked.Add("target"); return [target]; });

        Assert.True(await game.CastAsync(game.Alice, axe));

        Assert.Equal(offered ? ["discard a card | pay {5}", "target"] : ["target"], asked);
        Assert.Equal(offered ? 0 : mana - 2, game.Alice.ManaPool.Total);
        Assert.Equal(offered ? ZoneType.Hand : ZoneType.Graveyard, spare.Zone);
    }

    // CR 601.2h, 732.1: when what was chosen is gone, the cast is taken back. The other way is not paid in its place.
    [Fact]
    public async Task LosingTheChosenSacrificeDoesNotDiscardInstead()
    {
        using var game = new TestGame();
        var shards = game.Place(game.Alice, "Bone Shards", ZoneType.Hand);
        var spare = game.Place(game.Alice, "Swamp", ZoneType.Hand);
        var fodder = game.Place(game.Alice, "Memnite");
        var target = game.Place(game.Bob, "Grizzly Bears");
        game.AddMana(game.Alice, "{B}");
        var asked = Answer(game, game.Alice, options => options.First(option => option.Label.StartsWith("sacrifice ", StringComparison.Ordinal)));
        game.Script(game.Alice).QueueTargetChoice(_ =>
        {
            game.Leave(fodder, ZoneType.Exile);
            return [target];
        });

        Assert.False(await game.CastAsync(game.Alice, shards));

        Assert.Single(asked);
        Assert.Equal(ZoneType.Hand, shards.Zone);
        Assert.Equal(ZoneType.Hand, spare.Zone);
        Assert.Equal(1, game.Alice.ManaPool.Total);
    }

    // CR 118.8, 702.85a: a cast without its mana cost pays the choice, and an earlier cast of the card has not answered it.
    [Fact]
    public async Task ACascadeAsksAgainAfterAnEarlierCastOfTheSameCard()
    {
        using var game = new TestGame();
        var axe = game.Place(game.Alice, "Lightning Axe", ZoneType.Hand);
        var spare = Enumerable.Range(0, 2).Select(_ => game.Place(game.Alice, "Mountain", ZoneType.Hand)).ToArray();
        var first = game.Place(game.Bob, "Hill Giant");
        var second = game.Place(game.Bob, "Hill Giant");
        game.AddMana(game.Alice, "{R}");
        Assert.True(await game.CastAsync(game.Alice, axe, first));
        await game.ResolveAsync();
        game.Services.Zones.MoveCard(axe, ZoneType.Graveyard, ZoneType.Library);
        var lands = Enumerable.Range(0, 5).Select(_ => (Permanent)game.Place(game.Alice, "Mountain")).ToArray();
        var elf = game.Place(game.Alice, "Bloodbraid Elf", ZoneType.Hand);
        game.AddMana(game.Alice, "{2}{R}{G}");
        game.Script(game.Alice).QueueYesNo(true);
        var asked = Answer(game, game.Alice, options => options.Single(option => option.IsMana));

        Assert.True(await game.CastAsync(game.Alice, elf));
        game.Script(game.Alice).QueueTargets([second]);
        await game.ResolveAsync();

        Assert.Equal(["discard a card | pay {5}"], asked);
        Assert.Equal(ZoneType.Graveyard, second.Zone);
        Assert.All(lands, land => Assert.True(land.IsTapped));
        Assert.Single(spare, card => card.Zone == ZoneType.Hand);
    }

    // CR 707.10: the copy keeps the answers of its original, a nested one included, and pays nothing.
    [Fact]
    public async Task ACopyKeepsHowItsOriginalWasPaidAndPaysNothing()
    {
        using var game = new TestGame(carol: new(), dave: new());
        var cycle = game.Place(game.Alice, "Feed the Cycle", ZoneType.Hand);
        var twincast = game.Place(game.Bob, "Twincast", ZoneType.Hand);
        var first = game.Place(game.Bob, "Hill Giant");
        var second = game.Place(game.Alice, "Hill Giant");
        var paid = Fx.CreateFood(game.Alice, game.Services.Zones);
        var kept = Fx.CreateFood(game.Bob, game.Services.Zones);
        var cards = Enumerable.Range(0, 3).Select(_ => game.Place(game.Alice, "Forest", ZoneType.Graveyard)).ToArray();
        game.AddMana(game.Alice, "{1}{B}");
        game.AddMana(game.Bob, "{U}{U}");
        Answer(game, game.Alice, options => options.First(option => option.Label.StartsWith("sacrifice ", StringComparison.Ordinal)));
        Assert.True(await game.CastAsync(game.Alice, cycle, first));
        var original = Assert.IsType<StackSpell>(game.Services.Stack.Top);

        Assert.True(await game.CastAsync(game.Bob, twincast, original, second));
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, first.Zone);
        Assert.Equal(ZoneType.Graveyard, second.Zone);
        Assert.False(paid.IsPresentOnBattlefield);
        Assert.True(kept.IsPresentOnBattlefield);
        Assert.All(cards, card => Assert.Equal(ZoneType.Graveyard, card.Zone));
    }

    // CR 701.20a: sight ends with the spell, or when the card leaves the hand. CR 608.2h: the receipt keeps what it was.
    [Fact]
    public async Task ARevealEndsWhenTheSpellGoesBackToTheHandOrTheCardLeavesIt()
    {
        using var game = new TestGame(carol: new(), dave: new());
        var adept = game.Place(game.Alice, "Silvergill Adept", ZoneType.Hand);
        var shown = game.Place(game.Alice, "Universal Automaton", ZoneType.Hand);
        var answer = game.Place(game.Bob, "Unsubstantiate", ZoneType.Hand);
        game.AddMana(game.Alice, "{1}{U}");
        game.AddMana(game.Bob, "{1}{U}");
        Assert.True(await game.CastAsync(game.Alice, adept));
        Assert.All(game.Players, player => Assert.True(HandReveals.IsVisibleTo(shown, player)));
        Assert.True(await game.CastAsync(game.Bob, answer, game.Services.Stack.Top!));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Hand, adept.Zone);
        Assert.False(HandReveals.IsVisibleTo(shown, game.Bob));

        game.AddMana(game.Alice, "{1}{U}");
        Assert.True(await game.CastAsync(game.Alice, adept));
        game.Services.Zones.MoveCard(shown, ZoneType.Hand, ZoneType.Graveyard);
        game.Services.Zones.MoveCard(shown, ZoneType.Graveyard, ZoneType.Hand);

        Assert.False(HandReveals.IsVisibleTo(shown, game.Bob));
        var receipt = Assert.Single(Assert.IsType<StackSpell>(game.Services.Stack.Top).PaidObjects);
        Assert.Equal(ObjectCostAction.Reveal, receipt.Action);
        Assert.Equal("Universal Automaton", Assert.Single(receipt.Objects).View.Name);
    }

    // CR 614.5, 701.68: a replacement that counts who puts the counters changes the number and the price is paid all the same.
    [Theory]
    [InlineData(true, 4)]
    [InlineData(false, 1)]
    public async Task BlightCountsAsCountersThePayerPuts(bool own, int counters)
    {
        using var game = new TestGame();
        game.Place(own ? game.Alice : game.Bob, "Vorinclex, Monstrous Raider");
        var chosen = Assert.IsAssignableFrom<Permanent>(game.Place(game.Alice, "Craw Wurm"));
        var spell = game.Place(game.Alice, "Wild Unraveling", ZoneType.Hand);
        var target = game.PushSpell(game.Bob, game.Place(game.Bob, "Hill Giant", ZoneType.Hand));
        game.AddMana(game.Alice, "{U}{U}");
        game.Script(game.Alice).OtherDeclarativeChoice = request => request.Candidates.Contains(chosen) ? [chosen] : null;

        Assert.True(await game.CastAsync(game.Alice, spell, target));

        Assert.Equal(counters, chosen.Counters.Count(CounterType.MinusOneMinusOne));
    }

    // CR 601.2b: a bot's forecast, asked while each question is open, changes nothing of the cast.
    [Fact]
    public async Task ALookByABotLeavesTheHalfAnnouncedCastAlone()
    {
        using var game = new TestGame();
        var player = game.Alice;
        var cycle = game.Place(player, "Feed the Cycle", ZoneType.Hand);
        var food = Fx.CreateFood(player, game.Services.Zones);
        var cards = Enumerable.Range(0, 3).Select(_ => game.Place(player, "Forest", ZoneType.Graveyard)).ToArray();
        var target = game.Place(game.Bob, "Hill Giant");
        game.AddMana(player, "{1}{B}{B}");
        Answer(game, player, options =>
        {
            _ = CreatureSacrificeActivationPolicy.NetCast(cycle, null, null, game.Context(player));
            return options.First(option => option.Label == "forage" || option.Label.StartsWith("sacrifice ", StringComparison.Ordinal));
        });
        game.Script(player).QueueTargetChoice(request =>
        {
            _ = CreatureSacrificeActivationPolicy.NetCast(cycle, null, null, game.Context(player));
            return [target];
        });

        Assert.True(await game.CastAsync(player, cycle));

        Assert.False(food.IsPresentOnBattlefield);
        Assert.All(cards, card => Assert.Equal(ZoneType.Graveyard, card.Zone));
        Assert.Equal(1, player.ManaPool.Total);
    }

    private static List<string> Answer(TestGame game, Player player, Func<IReadOnlyList<CostOption>, CostOption> choose)
    {
        var asked = new List<string>();
        game.Script(player).OtherDeclarativeChoice = request =>
        {
            if (request.Intent != BotIntent.CostOption) return null;
            var options = request.Candidates.Cast<CostOption>().ToArray();
            asked.Add(string.Join(" | ", options.Select(option => option.Label)));
            return [choose(options)];
        };
        return asked;
    }
}
