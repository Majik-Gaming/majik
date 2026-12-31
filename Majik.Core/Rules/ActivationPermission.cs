using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Mana;
using Majik.Core.Players;
using Majik.Core.Zones;

namespace Majik.Core.Rules;

/// <summary>CR 113.6 and 602.2 — permission to begin activating an ability of this object.</summary>
internal static class ActivationPermission
{
    internal static Player? DefaultActivator(ICard card) =>
        card.Zone is ZoneType.Battlefield or ZoneType.Stack ? card.Controller ?? card.Owner : card.Owner;

    /// <summary>CR 602.2 — whether an ability attached to this card may let a player who doesn't control it activate it.
    /// Every prompt asks this of every other player's permanent, so it reads the attached abilities as they are, before
    /// any effect applies; <see cref="WhyNot(IActivatedAbility, Player)"/> decides.</summary>
    internal static bool MayInviteOthers(ICard source)
    {
        if (source is not Card card) return false;
        var abilities = card.AbilitiesOfEveryFace;
        for (var i = 0; i < abilities.Count; i++)
            if (abilities[i] is ActivatedAbility { AnyPlayerMayActivate: true }) return true;
        return false;
    }

    internal static ValidationResult? WhyNot(IActivatedAbility ability, Player player)
    {
        if (ability.Source is not Card card)
            return ability.Source is Emblem emblem && !ReferenceEquals(emblem.Controller, player)
                ? ValidationResult.Invalid($"Only {emblem.SourceName}'s controller can activate its ability (CR 602.2)",
                    new RuleViolation("602.2", "only the controller may activate"))
                : null;

        if (!card.HasAttachedAbility(ability))
            return ValidationResult.Invalid(MissingAbility(card), new RuleViolation("113.6", "source does not have ability"));

        if (card is Permanent { IsPhasedOut: true } || !ActivationZone.WorksFrom(ability, card.Zone))
        {
            var zone = ActivationZone.Of(ability);
            var message = zone == ZoneType.Battlefield ? BattlefieldOnly(card)
                : $"{card.Name}'s ability works only from the {zone.ToString().ToLowerInvariant()} (CR 113.6)";
            return ValidationResult.Invalid(message, new RuleViolation("113.6", "ability does not function in this zone"));
        }

        if (!ReferenceEquals(DefaultActivator(card), player)
            && !(card.IsPresentOnBattlefield && ability is ActivatedAbility { AnyPlayerMayActivate: true }))
        {
            var message = card.Zone is ZoneType.Battlefield or ZoneType.Stack ? ControllerOnly(card)
                : $"Only {card.Name}'s owner can activate its ability there (CR 602.2)";
            return ValidationResult.Invalid(message, new RuleViolation("602.2", "player may not activate this ability"));
        }

        return !card.IsPresentOnBattlefield && !CardImplementation.IsPlayable(card, out var notPlayable)
            ? ValidationResult.Invalid(notPlayable ?? $"{card.Name} is not playable",
                new RuleViolation("113.6", "card is not playable"))
            : null;
    }

    internal static string? WhyNot(LoyaltyAbility ability, Player player)
    {
        var card = ability.Source;
        if (!card.HasAttachedAbility(ability)) return MissingAbility(card);
        if (!card.IsPresentOnBattlefield) return BattlefieldOnly(card);
        return ReferenceEquals(DefaultActivator(card), player) ? null : ControllerOnly(card);
    }

    /// <summary>
    /// CR 605.3a, 602.2, 113.6 — why <paramref name="player"/> may not begin to activate the mana ability
    /// <paramref name="ability"/> now, or null. The same questions as an activated ability, in the same order:
    /// the source has the ability now, it works from the zone the source is in, and the player is who may
    /// activate it. It resolves immediately after activation (CR 605.3b).
    /// </summary>
    internal static string? WhyNot(IManaAbility ability, Player player)
    {
        var mana = DampingSphereCappedManaAbility.Unwrap(ability);
        // A permission to pay life for mana belongs to the one player it was granted to and is in no zone.
        // Any other source that is not a card (an ability built for a player) has only its controller.
        if (mana.Source is ManaPaymentPermission or not Card)
            return ReferenceEquals(mana.Controller, player) ? null : "Player does not control this mana ability (CR 602.2)";

        var card = (Card)mana.Source;
        if (!Has(card, mana, player)) return MissingAbility(card);
        if (card is Permanent { IsPhasedOut: true } || !ActivationZone.WorksFrom(mana, card.Zone))
        {
            var zone = ActivationZone.Of(mana);
            return zone == ZoneType.Battlefield ? BattlefieldOnly(card)
                : $"{card.Name}'s ability works only from the {zone.ToString().ToLowerInvariant()} (CR 113.6)";
        }
        if (ReferenceEquals(DefaultActivator(card), player)) return null;
        return card.Zone is ZoneType.Battlefield or ZoneType.Stack ? ControllerOnly(card)
            : $"Only {card.Name}'s owner can activate its ability there (CR 602.2)";
    }

    // CR 305.6 — a type can give an intrinsic ability through a printed frame or a continuous effect.
    // Either way the land must still have that type. Other mana abilities must be attached to the card.
    private static bool Has(Card card, IManaAbility ability, Player player) =>
        ability is ManaAbility { GivenBy: { } basic } && card is Permanent land
            && (land.ActiveEffects ?? ContinuousEffectsServiceProvider.Get(player)) is { } layers
            ? EffectiveManaAbilities.Gives(land, layers, basic)
            : card.HasAttachedAbility(ability);

    private static string MissingAbility(Card card) => $"{card.Name} does not have that ability (CR 113.6)";
    private static string BattlefieldOnly(Card card) => $"{card.Name}'s ability works only on the battlefield (CR 113.6)";
    private static string ControllerOnly(Card card) => $"Only {card.Name}'s controller can activate its ability (CR 602.2)";
}
