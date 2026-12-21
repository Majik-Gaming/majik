using FluentAssertions;
using Majik.Bot;
using Majik.Bot.Tests.Helpers;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Counters;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests;

/// <summary>
/// #6467 — the bot asks the payment search what it can pay and answers a
/// payment from it, within a bound on search states beside many identical
/// paid tap filters.
/// </summary>
public class BotPaidFilterGroupPaymentTests
{
    [Fact]
    public async Task WithFiftyFilters_TheBotKnowsWhatItCanPay_AndPaysIt()
    {
        var s = new BotTestScenario();
        s.Game.Place(s.Self, "Wastes", ZoneType.Battlefield);
        for (var i = 0; i < 50; i++) s.Game.Place(s.Self, "Dimir Signet", ZoneType.Battlefield);
        var request = TestPayments.Request(s.Self, "{51}");
        ManaPaymentResolver.ResetSearchStates();

        BotPlayerAgent.CanPay(s.Self, ManaCost.Parse("{52}")).Should().BeFalse();
        BotPlayerAgent.CanPay(s.Self, ManaCost.Parse("{51}")).Should().BeTrue();
        var answer = await new BotPlayerAgent(s.Self, new BotConfig("Burn")).ChoosePaymentAsync(s.Context, request);

        request.Check(answer).Should().BeNull();
        ManaPaymentResolver.OrderedSearchStatesTotal.Should().BeInRange(1, 1_000);
    }

    [Theory]
    [InlineData("Cabal Coffers")]
    [InlineData("Cabal Stronghold")]
    public async Task BotSkipsMissingColorsBesideADepartingManaSource(string producer)
    {
        using var game = new TestGame(alice: new(Life: 40), format: Majik.Core.Rules.GameFormat.Legacy);
        var payer = game.Alice;
        game.SetTurn(payer, turn: 4);
        var bot = new BotPlayerAgent(payer, new BotConfig("Default", Strategy: "heuristic", RandomSeed: 6716));
        await game.EnterAsync(game.Bob, "Overabundance");
        await game.EnterAsync(payer, "Worship");
        game.Place(payer, "Hill Giant");
        foreach (var name in new[] { "Forest", "Plains", "Swamp", "Mountain", "Wastes",
                     "Snow-Covered Forest", "Snow-Covered Plains", "Snow-Covered Swamp" })
            game.Place(payer, name);
        game.Place(payer, producer);
        var mine = (Permanent)await game.EnterAsync(payer, "Gemstone Mine");
        CountersService.Remove(mine, CounterType.Mining, 2);
        game.Place(payer, "Cryptic Command", ZoneType.Hand);
        var elves = game.Place(payer, "Llanowar Elves", ZoneType.Hand);

        ManaPaymentResolver.ResetSearchStates();
        var action = await bot.ChoosePriorityActionAsync(game.Context(payer));

        action.Should().BeOfType<PriorityAction.CastSpell>().Which.Card.Should().BeSameAs(elves);
        ManaPaymentResolver.SearchStatesTotal.Should().BeLessThanOrEqualTo(512);
        Assert.Equal(40, payer.LifeTotal);
        Assert.Equal(1, mine.Counters.Count(CounterType.Mining));
    }
}
