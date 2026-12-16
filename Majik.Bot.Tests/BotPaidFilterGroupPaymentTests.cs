using FluentAssertions;
using Majik.Bot;
using Majik.Bot.Tests.Helpers;
using Majik.Core.Costs;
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
}
