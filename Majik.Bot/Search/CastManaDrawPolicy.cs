using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Mana;
using Majik.Core.Payments;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.ValueObjects;

namespace Majik.Bot.Search;

internal static class CastManaDrawPolicy
{
    // Only improve an existing legal proposal. A free source producing one unit can replace another such source
    // paying a generic symbol. Leave any other cost, restricted payment or source with several units to the judge.
    internal static PaymentAnswer? PreferColors(GameContext game, Player caster, PaymentRequest request)
    {
        if (request.Cost.Spend.Spell is null
            || request.Source is not Card { Definition.Faces: [{ Spell.Effect: { } printed }] } source
            || !CastManaDrawForecast.Reads(printed)
            || game.SpellDefinitions?.Invoke(source, caster) is not { Effect: { } effect } definition
            || !CastManaDrawForecast.Reads(effect) || request.Proposal is not { } plan) return null;

        var max = DrawRule.Spare(game, caster, source);
        var colors = plan.Assignments.GroupBy(assignment => assignment.Unit.Color)
            .ToDictionary(group => group.Key, group => group.Count());
        var distinct = colors.Keys.Count(color => color != ManaColor.Colorless);
        if (max <= distinct || !plan.Assignments.Any(assignment => assignment.Pays.Kind == CostSymbolKind.Generic
                && (assignment.Unit.Color == ManaColor.Colorless || colors[assignment.Unit.Color] > 1))) return null;

        var offers = request.Abilities.Where(IsPlainLand).ToList();
        var selected = plan.Activations.Select(use => use.Source).ToHashSet();
        var assignments = plan.Assignments.ToBuilder();
        var activations = plan.Activations.ToBuilder();

        for (var i = 0; i < assignments.Count && distinct < max; i++)
        {
            var paid = assignments[i];
            var color = paid.Unit.Color;
            if (paid.Pays.Kind != CostSymbolKind.Generic || color != ManaColor.Colorless && colors[color] <= 1) continue;
            var activated = 0;
            while (activated < plan.Activations.Length && plan.Activations[activated].Source != paid.Unit.Source) activated++;
            if (activated == plan.Activations.Length || !offers.Any(offer => offer.Use.Source == paid.Unit.Source
                    && offer.Use.Ability == plan.Activations[activated].Ability && offer.Makes[0] == paid.Unit)) continue;
            // A source can also have produced floating mana before the cost. Swapping it must leave those units alone.
            if (plan.Assignments.Count(assignment => assignment.Unit.Source == paid.Unit.Source) != 1) continue;
            var other = offers.FirstOrDefault(offer => !selected.Contains(offer.Use.Source)
                && offer.Makes[0].Color != ManaColor.Colorless && !colors.ContainsKey(offer.Makes[0].Color));
            if (other is null) break;
            activations[activated] = other.Use;
            assignments[i] = paid with { Unit = other.Makes[0] };
            colors[color]--;
            colors.Add(other.Makes[0].Color, 1);
            selected.Add(other.Use.Source);
            distinct++;
        }

        if (assignments.SequenceEqual(plan.Assignments)) return null;
        var forecast = CastManaDrawForecast.WithCount(definition, distinct);
        if (LifeLossRule.RefusesCast(game, caster, source, forecast, free: false)) return null;

        var answer = PaymentAnswer.Of(plan with { Activations = activations.ToImmutable(), Assignments = assignments.ToImmutable() });
        return request.Check(answer) is null ? answer : null;
    }

    private static bool IsPlainLand(ManaAbilityOffer offer) =>
        offer.Ability is { TapsAsCost: true, HasAdditionalCost: false, CostSacrificesOrDiscards: false }
        && offer.Makes is [ManaUnit { Restriction: null, Rider: null, Treasure: false }]
        && CurrentCharacteristics.HasSupertype(offer.Source, CardSupertype.Basic);
}
