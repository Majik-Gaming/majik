using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Effects;

namespace Majik.TestSupport;

/// <summary>Printed registrations for card audits, including children that are inactive below their own station symbol.</summary>
public static class PrintedAbilities
{
    /// <summary>CR 722.2a. The registration belongs to the station symbol on the card's own printed face.</summary>
    public static bool IsStationGrant(Card card, IAbility registration) =>
        registration is ConditionalSelfGrant { IsUnderOwnSymbol: true, ChargeThreshold: not null }
        && card.OnPrintedFace(registration, 0, out _) && card.PrintedSectionGate(registration) is null;

    /// <summary>The ordinary abilities seen by the audit and the children of its own printed station grants.</summary>
    public static IEnumerable<IAbility> IncludingStationSymbols(ICard card)
    {
        var ordinary = card.Abilities;
        foreach (var ability in ordinary) yield return ability;
        if (card is not Card built) yield break;

        foreach (var grant in built.AbilitiesOfEveryFace.OfType<ConditionalSelfGrant>())
            if (IsStationGrant(built, grant)
                && (grant.Ability is not TriggeredAbility trigger
                    || trigger.GrantedByConditionalSelfGrant && ReferenceEquals(trigger.Source, card))
                && !ordinary.Contains(grant.Ability))
                yield return grant.Ability;
    }
}
