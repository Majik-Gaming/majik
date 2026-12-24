using FluentAssertions;
using Majik.Bot.Tests.Helpers;
using Majik.Core.Costs;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Bot.Tests.Search;

/// <summary>CR 601.2b, 702.33g: a spell whose only target needs the kicker is one the bot casts kicked, never unkicked.</summary>
public sealed class KickedOnlyTargetBotTests
{
    [Fact]
    public async Task TheBotKicksARemovalSpellThatOnlyHasATargetWhenKicked()
    {
        var s = new BotTestScenario();
        foreach (var land in new[] { "Forest", "Forest", "Swamp", "Swamp" }) s.Game.Place(s.Self, land, ZoneType.Battlefield);
        s.Game.Place(s.Opponent, "Hill Giant", ZoneType.Battlefield);
        var card = s.Game.Place(s.Self, "Tear Asunder", ZoneType.Hand);
        var bot = new BotPlayerAgent(s.Self, new BotConfig("Default", Strategy: "heuristic", RandomSeed: 1));

        var chosen = await bot.ChoosePriorityActionAsync(s.Game.Context(s.Self));

        var cast = chosen.Should().BeOfType<PriorityAction.CastSpell>().Subject;
        cast.Card.Should().BeSameAs(card);
        cast.AdditionalCosts.Should().ContainSingle(cost => cost is KickerAdditionalCost);
    }
}
