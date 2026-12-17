using FluentAssertions;
using Majik.Bot.Heuristic;
using Majik.Bot.Tests.Helpers;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Bot.Tests;

/// <summary>#6517 — the bot casts a spell that searches for a land (CR 608.2c, 701.23).</summary>
public sealed class LandSearchSpellBotTests
{
    [Theory]
    [InlineData("Farseek")]
    [InlineData("Nature's Lore")]
    [InlineData("Sylvan Scrying")]
    public async Task ASearchSpellInHandIsCast(string name)
    {
        var s = new BotTestScenario(deck: ["Forest", "Plains", "Island"]);
        s.Game.Place(s.Self, "Forest");
        s.Game.Place(s.Self, "Forest");
        var spell = s.Game.Place(s.Self, name, ZoneType.Hand);

        var action = await new HeuristicBotAgent().ChoosePriorityActionAsync(s.Context);

        action.Should().BeOfType<PriorityAction.CastSpell>().Which.Card.Should().BeSameAs(spell);
    }
}
