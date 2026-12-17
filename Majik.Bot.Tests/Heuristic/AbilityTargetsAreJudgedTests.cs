using System.Reflection;
using Majik.Bot.Heuristic;
using Majik.Core.Abilities;
using Majik.Core.Definitions;
using Majik.Core.Players.Agents;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests.Heuristic;

/// <summary>
/// #6388 — a defined ability whose instructions say what they do to a target hands them to the bot on
/// that target's request, so a new ability frame can't leave the bot guessing whom to aim at.
/// </summary>
[Trait("Category", "Guard")]
public sealed class AbilityTargetsAreJudgedTests
{
    [Fact]
    public void EveryDescribedTargetOfADefinedAbility_IsJudgedFromItsRequest()
    {
        var described = typeof(CardDefinition).Assembly.GetTypes()
            .Where(t => t.Namespace?.StartsWith("Majik.Core.CardData.Defined", StringComparison.Ordinal) == true)
            .Select(t => t.GetProperty("Definition", BindingFlags.Public | BindingFlags.Static)?.GetValue(null))
            .OfType<CardDefinition>()
            .Where(d => d.Faces is [var face] && face.Abilities.Any(HasADescribedTarget))
            .Select(d => d.Name)
            .Distinct()
            .Order(StringComparer.Ordinal)
            .ToList();

        using var game = new TestGame();
        var unjudged = described
            .Where(name => !game.Place(game.Alice, name, ZoneType.Hand).Abilities
                .SelectMany(Requests)
                .Any(r => TargetEffect.OfRequest(game.Context(game.Alice), game.Alice, r).Polarity != TargetPolarity.Unknown))
            .ToList();

        Assert.True(described.Count >= 80, $"only {described.Count} cards with a described target found");
        Assert.True(unjudged.Count == 0, "Target the bot can't judge: " + string.Join(", ", unjudged));
    }

    private static bool HasADescribedTarget(object ability) =>
        ability.GetType().GetProperty("Effect")?.GetValue(ability) is EffectDef effect
        && ability.GetType().GetProperty("Targets")?.GetValue(ability) is IReadOnlyCollection<TargetSpec> targets
        && Enumerable.Range(0, targets.Count)
            .Any(slot => TargetEffect.OfSlot(effect, slot) is { Polarity: not TargetPolarity.Unknown });

    private static IEnumerable<TargetRequest> Requests(IAbility ability) => ability switch
    {
        TriggeredAbility triggered => triggered.TargetRequests,
        ActivatedAbility activated => activated.TargetRequests,
        _ => [],
    };
}
