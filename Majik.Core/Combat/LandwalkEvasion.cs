using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Players;

namespace Majik.Core.Combat;

/// <summary>CR 702.14c. Match layer-6 abilities against the defending player's current lands.</summary>
internal static class LandwalkEvasion
{
    internal static Landwalk? Forbids(Permanent attacker, Player defender, ContinuousEffectsService? effects,
        ref DeclarationAnswers answers)
    {
        var walks = KeywordsOn(attacker);
        if (walks == 0) return null;

        // Without a single service, one pair's detached fallback could differ from another's.
        var matching = walks & answers.LandsForLandwalk(defender, effects);
        if (matching == 0) return null;
        foreach (var walk in Landwalk.All)
            if ((matching & walk.Bit) != 0) return walk;
        return null;
    }

    private static uint KeywordsOn(Permanent attacker)
    {
        if (attacker.ActiveEffects is { } effects) return effects.LandwalkKeywordsOf(attacker);
        uint walks = 0;
        var abilities = attacker.Abilities;
        for (var i = 0; i < abilities.Count; i++)
            if (abilities[i] is KeywordAbility keyword)
                walks |= Landwalk.Find(keyword.Keyword)?.Bit ?? 0;
        return walks;
    }

    internal static uint LandsOf(Player defender, ContinuousEffectsService? effects)
    {
        uint matches = 0;
        var cards = defender.Zones.Battlefield.CardsView;
        for (var i = 0; i < cards.Count; i++)
        {
            if (cards[i] is not Permanent land || !ReferenceEquals(land.Controller ?? land.Owner, defender)) continue;
            matches = (effects ?? land.ActiveEffects)?.MatchingLandwalksOf(land, matches)
                ?? Landwalk.Matching(CurrentCharacteristics.Types(land), CurrentCharacteristics.Subtypes(land), land.GetEffectiveSupertypes(), matches);
        }
        return matches;
    }
}
