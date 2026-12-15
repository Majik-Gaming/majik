using FluentAssertions;
using Majik.Bot.Evaluation;
using Majik.Bot.Heuristic;
using Majik.Bot.Tests.Helpers;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Bot.Tests;

/// <summary>
/// CR 116.2b, 701.40b — turning a manifested creature card face up is a special action the bot is offered
/// at priority (#3914). It takes it when the creature underneath is the bigger body, and leaves it when not.
/// </summary>
[Trait("Category", "Guard")]
public sealed class TurnFaceUpPolicyTests
{
    private static ManifestedCreature Manifest(BotTestScenario s)
    {
        using var scope = s.Game.Game.EnterScope();
        return ManifestEffect.Resolve(s.Self, s.Game.Services.Zones)!;
    }

    [Fact]
    public void ItTurnsUpAManifestedCreatureWhoseBodyIsBigger()
    {
        var s = new BotTestScenario(deck: ["Kalonian Tusker", "Forest"]);
        var faceDown = Manifest(s);
        s.Game.AddMana(s.Self, "GG");

        var action = new PriorityPolicy(ArchetypeWeights.Default).Pick(s.Game.Context(s.Self), s.Self);

        action.Should().BeOfType<PriorityAction.TurnFaceUp>("a 3/3 for {G}{G} beats the 2/2 it is");
        ((PriorityAction.TurnFaceUp)action).Permanent.Should().BeSameAs(faceDown);
    }

    [Fact]
    public void ItLeavesAManifestedCreatureWhoseBodyIsSmaller()
    {
        var s = new BotTestScenario(deck: ["Memnite", "Forest"]);
        Manifest(s);
        s.Game.AddMana(s.Self, "GG");

        var action = new PriorityPolicy(ArchetypeWeights.Default).Pick(s.Game.Context(s.Self), s.Self);

        action.Should().NotBeOfType<PriorityAction.TurnFaceUp>("a 1/1 is worse than the 2/2 it is");
    }
}
