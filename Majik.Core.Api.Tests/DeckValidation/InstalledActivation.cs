using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Keywords;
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
            || live.KeywordName != (expected.Boast ? BoastAbility.Keyword : null) || live.TimesEachTurn is not null)
            return "the turn limit or keyword condition differs";
        if (live.ActivatedFrom != expected.ActivatedFrom || live.AlsoActivatedFrom is not null)
            return "the activation zone differs";

        var costs = live.Costs;
        if (costs.Count != expected.Costs.Count) return $"expected {expected.Costs.Count} costs, installed {costs.Count}";
        var tapsSource = expected.Costs.Any(part => part is CostDef.TapSelf);
        for (var i = 0; i < costs.Count; i++)
            if (!MatchesCost(expected.Costs[i], costs[i], source, tapsSource))
                return $"cost {i + 1} expected {expected.Costs[i]}, installed {costs[i].GetType().Name} ({costs[i].Description})";

        if (live.TargetRequests.Count != expected.Targets.Count) return "the target request count differs";
        if (live.DamageDivision != (expected.Effect as EffectDef.DivideDamage)?.Division)
            return "the damage allocation differs";
        for (var i = 0; i < live.TargetRequests.Count; i++)
        {
            // The whole request, so no field of it can narrow the choice unseen. The
            // JSON selector is executable: its request is the one the interpreter
            // emitted for the typed target in the audit.
            var request = json is null ? TargetRequest.For(expected.Targets[i], expected.Effect) : json.Requests[i];
            if (live.TargetRequests[i] != request)
                return $"target {i + 1} expected {request}, installed {live.TargetRequests[i]}";
        }
        return null;
    }

    private static bool MatchesCost(CostDef expected, ICost live, ICard source, bool tapsSource) => (expected, live) switch
    {
        (CostDef.Mana mana, ManaCostCost cost) when cost.GetType() == typeof(ManaCostCost) =>
            ManaCost.Parse(mana.Cost) == cost.Cost,
        (CostDef.Life life, PayLifeCost payment) => life.Amount == payment.Amount,
        (CostDef.Energy energy, PayEnergyCost payment) => energy.Amount == payment.Amount,
        (CostDef.LifeForCommanderIdentity, PayLifeForCommanderIdentityCost) => true,
        (CostDef.TapSelf, AdditionalCost { CostType: AdditionalCostType.Tap } tap) =>
            ReferenceEquals(tap.Permanent, source),
        (CostDef.SacrificeSelf, AdditionalCost { CostType: AdditionalCostType.Sacrifice } sacrifice) =>
            ReferenceEquals(sacrifice.Permanent, source),
        (CostDef.ExileSelf { FromYourGraveyard: false }, ExileSelfCost exile) => ReferenceEquals(exile.Self, source),
        (CostDef.ExileSelf { FromYourGraveyard: true }, ExileSelfFromGraveyardCost exile) => ReferenceEquals(exile.Self, source),
        (CostDef.PutCounters { Recipient: CounterRecipient.Source } put, AddCounterCost payment) =>
            !payment.SpendsOtherPermanent(source) && payment.CounterType == put.Counter && payment.Amount == put.Count,
        (CostDef.PutCounters { Blights: true } blight, MinusCounterOnCreatureAdditionalCost { Blights: true } payment) =>
            payment.Count == blight.Count,
        (CostDef.RemoveCounters removal, AdditionalCost { CostType: AdditionalCostType.RemoveCounters } payment) =>
            ReferenceEquals(payment.Permanent, source) && payment.CounterType == removal.Counter
            && payment.CounterAmount == removal.Count,
        (CostDef.DiscardSelf, DiscardSelfCost { Cycling: false } discard) => ReferenceEquals(discard.Self, source),
        (CostDef.Discard { Count: 1, Filter: null, Group: null }, DiscardACardCost) => true,
        (CostDef.Discard { Filter: null, Group: null } discard, DiscardCardsCost cost) =>
            discard.Count == cost.CardCount,
        (CostDef.Discard discard, DiscardFilteredCost cost) =>
            cost.Selection.Matches(discard.Filter ?? ObjectFilter.Any, discard.Count, source, discard.Group),
        (CostDef.Sacrifice sacrifice, SacrificeFilteredCost cost) =>
            cost.Selection.Matches(sacrifice.Filter, sacrifice.Count, source, sacrifice.Group),
        (CostDef.TapPermanents tap, TapUntappedPermanentsCost cost) =>
            cost.Matches(tap.Count, tap.Noun, tap.ExcludeSource || tapsSource ? source as Permanent : null),
        (CostDef.ReturnPermanents returned, ReturnPermanentYouControlCost cost) => cost.CardCount == returned.Count
            && cost.Description == "Return " + returned.Noun + " you control to " + (returned.Count == 1 ? "its" : "their") + " owner's hand",
        (CostDef.TapTotalPower tap, TapCreaturesWithTotalPowerCost cost) => cost.Matches(tap.Power, tap.Crews, source as Permanent),
        _ => false,
    };
}
