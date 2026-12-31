using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Game;

namespace Majik.Core.Players.Agents;

/// <summary>CR 702.190. Compare what is given up with the spell and the chance to reuse an entry ability.</summary>
internal static class SneakReturnPolicy
{
    internal static bool InWindow(ICard card, GameContext context) =>
        TurnCastPrice.On(card)?.Keyword == AlternativePriceKeyword.Sneak
        && TurnCastPrice.Of(AlternativePriceKeyword.Sneak)!.WindowIsOpen(context, context.Self);

    internal static IReadOnlyList<ICard> Order(IEnumerable<Permanent> creatures) =>
        creatures.OrderBy(Loss).ToList<ICard>();

    internal static bool Improves(ICard spell, PrintedAlternativeCost price, Player caster)
    {
        if (price.Eligible(0, spell, caster).FirstOrDefault() is not Permanent returned) return false;
        var damage = CombatDamageAssignment.EstimateUnblockedDamage(returned);
        var incoming = spell is Permanent creature ? Body(creature) : 0;
        var replacementDamage = spell is Permanent attacker ? CombatDamageAssignment.EstimateUnblockedDamage(attacker) : 0;
        if (CombatStatus.Of(caster) is { } combat && combat.DefenderOf(returned) is Player defender)
        {
            var total = combat.AttackingCreatures().Where(p => combat.IsUnblocked(p) && ReferenceEquals(combat.DefenderOf(p), defender))
                .Sum(CombatDamageAssignment.EstimateUnblockedDamage);
            if (total >= defender.LifeTotal && total - damage + replacementDamage < defender.LifeTotal) return false;
        }
        return Loss(returned) <= incoming + replacementDamage + ReplayValue(spell)
            + (spell is Permanent ? 0 : Majik.Core.Rules.SpellManaValue.Of(spell));
    }

    private static int Loss(Permanent creature) =>
        Body(creature) + CombatDamageAssignment.EstimateUnblockedDamage(creature)
        - ReplayValue(creature) + (creature.IsToken || creature.Owner != creature.Controller ? 2 : 0);

    private static int Body(Permanent creature) =>
        Math.Max(0, creature.GetEffectivePower()) + Math.Max(0, creature.GetEffectiveToughness());

    private static int ReplayValue(ICard card) =>
        card is Permanent { IsToken: false, Definition.Faces: [{ } face, ..] }
            && face.Abilities.Any(ability => ability is TriggeredAbilityDef { When: TriggerDef.EntersSelf }) ? 2 : 0;
}
