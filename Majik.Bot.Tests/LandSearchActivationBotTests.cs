using FluentAssertions;
using Majik.Bot.Evaluation;
using Majik.Bot.Heuristic;
using Majik.Bot.Tests.Helpers;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.TestSupport;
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

    // The whole decision, not the score alone: a check every bot shares can refuse what the score likes.
    [Theory]
    [InlineData("Evolving Wilds", "", false)]
    [InlineData("Evolving Wilds", "", true)]
    [InlineData("Fabled Passage", "", false)]
    [InlineData("Fabled Passage", "", true)]
    [InlineData("Bant Panorama", "1", false)]
    [InlineData("Bant Panorama", "1", true)]
    [InlineData("Sakura-Tribe Elder", "", false)]
    [InlineData("Expedition Map", "2", false)]
    public async Task TheBotActivatesALandSearch(string name, string mana, bool shipped)
    {
        var s = new BotTestScenario(deck: ["Forest", "Mountain", "Island"]);
        var source = (Permanent)s.Game.Place(s.Self, name);
        source.ClearSummoningSickness();
        if (mana.Length > 0) s.Game.AddMana(s.Self, mana);

        var action = await Bot(s.Self, shipped).ChoosePriorityActionAsync(s.Context);

        action.Should().BeOfType<PriorityAction.ActivateAbility>().Which.Ability.Source.Should().BeSameAs(source);
    }

    // CR 701.23a. With only Forests out, neither bot fetches one more because its name comes first.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ALandSearchDoesNotPreferTheFirstName(bool shipped)
    {
        var seat = new TestSeat(Deck: ["Island", "Mountain", "Forest", "Swamp"]);
        using var game = new TestGame(seat, seat);
        for (var i = 0; i < 3; i++) game.Place(game.Alice, "Forest");
        game.SetAgent(game.Alice, Bot(game.Alice, shipped));
        game.SetTurn(game.Alice);
        var revealed = game.Record<CardRevealedEvent>();

        await game.EnterAsync(game.Alice, "Borderland Ranger");
        await game.ResolveAsync();

        revealed.Should().ContainSingle().Which.Card.Name.Should().NotBe("Forest");
    }

    private static IPlayerAgent Bot(Player player, bool shipped) =>
        shipped ? BotSeat.Create(player, "Default", 71, "heuristic") : new HeuristicBotAgent();
}
