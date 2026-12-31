using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Combat;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Rules;
using Majik.Core.Zones;

namespace Majik.Core.Players.Agents;

/// <summary>Rate the public combat and activation options a ban removes.</summary>
internal static class PermanentBanWorth
{
    internal static int Detain(Player you, Permanent bearer)
    {
        if (bearer.Controller is not { } controller || !ContextOpponents.AreOpposed(you, controller)
            || bearer.ActiveEffects is not { } effects) return 0;
        var value = Activations(bearer, excludesMana: false, alreadyAttached: false);
        if (!bearer.IsEffectivelyCreature()) return value;

        var power = Math.Max(0, bearer.GetEffectivePower());
        if (BlockLegality.CanAttackAfterUntap(bearer, effects, withHaste: true)) value += 2 + 3 * power;
        if (!effects.HasRestriction(bearer, CombatRestriction.CannotBlock))
            value += 2 + power + Math.Max(0, bearer.GetEffectiveToughness());
        return value;
    }

    internal static int Activations(Permanent bearer, bool excludesMana, bool alreadyAttached)
    {
        var value = 0;
        foreach (var ability in bearer.Abilities)
        {
            value = Math.Max(value, ability switch
            {
                IManaAbility mana => !excludesMana && ActivationZone.WorksFrom(mana, ZoneType.Battlefield)
                    && (alreadyAttached || !ActivatedAbilityRestrictions.IsManaAbilityRestricted(mana)) ? 10 : 0,
                LoyaltyAbility loyalty when alreadyAttached || !ActivatedAbilityRestrictions.IsLoyaltyAbilityRestricted(loyalty) => 16,
                IActivatedAbility activated when ActivationZone.WorksFrom(activated, ZoneType.Battlefield)
                    && (alreadyAttached || !ActivatedAbilityRestrictions.IsActivatedAbilityRestricted(activated)) => 8,
                _ => 0,
            });
        }
        return value;
    }

    internal static bool HasCrew(Permanent permanent) =>
        permanent.Abilities.OfType<ActivatedAbility>()
            .Any(ability => ability.Definition is ActivatedAbilityDef { Effect: EffectDef.BecomeCrewed });
}
