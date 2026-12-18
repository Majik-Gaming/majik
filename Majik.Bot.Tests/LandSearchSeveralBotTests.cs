using FluentAssertions;
using Majik.Bot.Heuristic;
using Majik.Bot.Tests.Helpers;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Bot.Tests;

/// <summary>#6517 step 3 — the bot casts a spell, and activates an ability, that searches for two lands.</summary>
public sealed class LandSearchSeveralBotTests
{
    [Theory]
    [InlineData("Explosive Vegetation")]
    [InlineData("Skyshroud Claim")]
    public async Task ASearchSpellInHandIsCast(string name)
    {
        var s = new BotTestScenario(deck: ["Forest", "Plains", "Forest"]);
        for (var i = 0; i < 4; i++) s.Game.Place(s.Self, "Forest");
        var spell = s.Game.Place(s.Self, name, ZoneType.Hand);

        var action = await new HeuristicBotAgent().ChoosePriorityActionAsync(s.Context);

        action.Should().BeOfType<PriorityAction.CastSpell>().Which.Card.Should().BeSameAs(spell);
    }

    [Fact]
    public async Task MyriadLandscape_IsActivatedForItsTwoLands()
    {
        var s = new BotTestScenario(deck: ["Forest", "Forest", "Plains"]);
        for (var i = 0; i < 2; i++) s.Game.Place(s.Self, "Forest");
        var landscape = (Permanent)s.Game.Place(s.Self, "Myriad Landscape");

        var action = await new HeuristicBotAgent().ChoosePriorityActionAsync(s.Context);

        action.Should().BeOfType<PriorityAction.ActivateAbility>()
            .Which.Ability.Source.Should().BeSameAs(landscape);
    }
}
