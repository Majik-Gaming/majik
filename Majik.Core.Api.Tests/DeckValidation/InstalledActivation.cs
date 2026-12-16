using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Players.Agents;
using Majik.Core.Targeting;
using ManaCost = Majik.Core.ValueObjects.ManaCost;

namespace Majik.Core.Api.Tests.DeckValidation;

/// <summary>The CR 602 declaration and the objects the activation pipeline will actually use.</summary>
internal static class InstalledActivation
{
    internal static ActivatedAbilityDef? DefinitionOf(ActivatedAbility ability) =>
        ability.Definition as ActivatedAbilityDef ?? ConstructionAudit.Current?.JsonInput(ability)?.Definition;

    internal static string? Difference(ActivatedAbilityDef expected, ActivatedAbility live)
    {
        if (live.Source is not ICard source) return "source is not a card";
        var json = live.Definition is null ? ConstructionAudit.Current?.JsonInput(live) : null;
        if (live.Definition is ActivatedAbilityDef)
        {
            if (live.Effects is not [ActivatedAbilityDef.BoundEffect effect] || effect.Node != expected.Effect
                || !ReferenceEquals(effect.Source, source))
                return "the bound effect or its source differs";
        }
        else if (json is null || json.Definition.Effect != expected.Effect
            || live.Effects is not [var instance] || !ReferenceEquals(instance, json.Instance))
        {
            return "no matching materialized JSON effect";
        }

        if (live.IsSorcerySpeed != expected.Timing.SorcerySpeed
            || live.CanActivateCheckCtx != expected.Timing.Gate || live.CanActivateCheck is not null || live.MinimumX != 0)
            return "the activation window differs";
        if (live.OnceEachTurn != (expected.Timing.OnceEachTurn || expected.Boast)
            || live.IsBoast != expected.Boast || live.TimesEachTurn is not null)
            return "the turn limit or boast condition differs";
        if (live.ActivatedFrom != expected.ActivatedFrom || live.AlsoActivatedFrom is not null)
            return "the activation zone differs";

        var costs = live.Costs;
        if (costs.Count != expected.Costs.Count) return $"expected {expected.Costs.Count} costs, installed {costs.Count}";
        for (var i = 0; i < costs.Count; i++)
            if (!MatchesCost(expected.Costs[i], costs[i], source))
                return $"cost {i + 1} expected {expected.Costs[i]}, installed {costs[i].GetType().Name} ({costs[i].Description})";

        if (live.TargetRequests.Count != expected.Targets.Count || live.DamageDivision is not null)
            return "the target request count or damage allocation differs";
        for (var i = 0; i < live.TargetRequests.Count; i++)
        {
            var spec = expected.Targets[i];
            var request = live.TargetRequests[i];
            // The JSON selector is executable. Its original request is the one
            // the interpreter emitted for the typed target in the audit.
            var expectedSpec = json is null ? spec : json.Requests[i].Spec;
            if (request.Spec != expectedSpec || request.ModeIndex is not null
                || request.PrintedMinTargets is { } min && min != spec.Min)
                return $"target {i + 1} expected {expectedSpec}, installed {request.Spec}";
        }
        return null;
    }

    private static bool MatchesCost(CostDef expected, ICost live, ICard source) => (expected, live) switch
    {
        (CostDef.Mana mana, ManaCostCost cost) when cost.GetType() == typeof(ManaCostCost) =>
            ManaCost.Parse(mana.Cost) == cost.Cost,
        (CostDef.TapSelf, AdditionalCost { CostType: AdditionalCostType.Tap } tap) =>
            ReferenceEquals(tap.Permanent, source),
        (CostDef.SacrificeSelf, AdditionalCost { CostType: AdditionalCostType.Sacrifice } sacrifice) =>
            ReferenceEquals(sacrifice.Permanent, source),
        (CostDef.Discard { Count: 1, Filter: null, Group: null }, DiscardACardCost) => true,
        (CostDef.Discard { Filter: null, Group: null } discard, DiscardCardsCost cost) =>
            discard.Count == cost.CardCount,
        (CostDef.Discard discard, DiscardFilteredCost cost) =>
            cost.Selection.Matches(discard.Filter ?? ObjectFilter.Any, discard.Count, source, discard.Group),
        (CostDef.Sacrifice sacrifice, SacrificeFilteredCost cost) =>
            cost.Selection.Matches(sacrifice.Filter, sacrifice.Count, source, sacrifice.Group),
        _ => false,
    };
}
