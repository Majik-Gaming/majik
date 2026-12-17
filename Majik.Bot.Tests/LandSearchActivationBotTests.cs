using FluentAssertions;
using Majik.Bot.Evaluation;
using Majik.Bot.Heuristic;
using Majik.Bot.Tests.Helpers;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Xunit;

namespace Majik.Bot.Tests;

/// <summary>#6431 — the bot cracks a land that searches (CR 602.1, 701.23).</summary>
public sealed class LandSearchActivationBotTests
{
    [Theory]
    [InlineData("Fabled Passage")]
    [InlineData("Mountain Valley")]
    [InlineData("Evolving Wilds")]
    public void CrackingALandScoresAbovePassing(string name)
    {
        var s = new BotTestScenario(deck: ["Forest", "Mountain", "Island"]);
        var card = (Permanent)s.Game.Place(s.Self, name);
        card.ClearSummoningSickness();
        var ability = card.Abilities.OfType<ActivatedAbility>()
            .Single(a => a.Definition is ActivatedAbilityDef { Effect: EffectDef.SearchForLands });

        var delta = ActivatedAbilityPolicy.ProjectActivateDelta(ability, s.Context, s.Self, ArchetypeWeights.Prowess);

        delta.Should().BeGreaterThan(0);
    }
}
