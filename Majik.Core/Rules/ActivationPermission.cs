using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Zones;

namespace Majik.Core.Rules;

/// <summary>CR 113.6 and 602.2 — permission to begin activating an ability of this object.</summary>
internal static class ActivationPermission
{
    internal static Player? DefaultActivator(ICard card) =>
        card.Zone is ZoneType.Battlefield or ZoneType.Stack ? card.Controller ?? card.Owner : card.Owner;

    internal static ValidationResult? WhyNot(IActivatedAbility ability, Player player)
    {
        if (ability.Source is not Card card)
            return ability.Source is Emblem emblem && !ReferenceEquals(emblem.Controller, player)
                ? ValidationResult.Invalid($"Only {emblem.SourceName}'s controller can activate its ability (CR 602.2)",
                    new RuleViolation("602.2", "only the controller may activate"))
                : null;

        if (!card.HasAttachedAbility(ability))
            return ValidationResult.Invalid(MissingAbility(card), new RuleViolation("113.6", "source does not have ability"));

        if (!ActivationZone.WorksFrom(ability, card.Zone))
        {
            var zone = ActivationZone.Of(ability);
            var message = zone == ZoneType.Battlefield ? BattlefieldOnly(card)
                : $"{card.Name}'s ability works only from the {zone.ToString().ToLowerInvariant()} (CR 113.6)";
            return ValidationResult.Invalid(message, new RuleViolation("113.6", "ability does not function in this zone"));
        }

        if (!ReferenceEquals(DefaultActivator(card), player))
        {
            var message = card.Zone is ZoneType.Battlefield or ZoneType.Stack ? ControllerOnly(card)
                : $"Only {card.Name}'s owner can activate its ability there (CR 602.2)";
            return ValidationResult.Invalid(message, new RuleViolation("602.2", "player may not activate this ability"));
        }

        return card.Zone != ZoneType.Battlefield && !CardImplementation.IsPlayable(card, out var notPlayable)
            ? ValidationResult.Invalid(notPlayable ?? $"{card.Name} is not playable",
                new RuleViolation("113.6", "card is not playable"))
            : null;
    }

    internal static string? WhyNot(LoyaltyAbility ability, Player player)
    {
        var card = ability.Source;
        if (!card.HasAttachedAbility(ability)) return MissingAbility(card);
        if (card.Zone != ZoneType.Battlefield) return BattlefieldOnly(card);
        return ReferenceEquals(DefaultActivator(card), player) ? null : ControllerOnly(card);
    }

    private static string MissingAbility(Card card) => $"{card.Name} does not have that ability (CR 113.6)";
    private static string BattlefieldOnly(Card card) => $"{card.Name}'s ability works only on the battlefield (CR 113.6)";
    private static string ControllerOnly(Card card) => $"Only {card.Name}'s controller can activate its ability (CR 602.2)";
}
