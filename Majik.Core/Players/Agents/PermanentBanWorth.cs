using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Combat;
using Majik.Core.Effects;
using Majik.Core.Game;

namespace Majik.Core.Players.Agents;

/// <summary>Rate the public combat and activation options a ban removes.</summary>
internal static class PermanentBanWorth
{
    internal static int Detain(Player you, Permanent bearer)
    {
        if (bearer.Controller is not { } controller || !ContextOpponents.AreOpposed(you, controller)
            || bearer.ActiveEffects is not { } effects) return 0;
        var value = Activations(bearer, effects, excludesMana: false, alreadyAttached: false);
        if (!bearer.IsEffectivelyCreature()) return value;

        var power = Math.Max(0, bearer.GetEffectivePower());
        if (BlockLegality.CanAttackAfterUntap(bearer, effects, withHaste: true)) value += 2 + 3 * power;
        if (!effects.HasRestriction(bearer, CombatRestriction.CannotBlock))
            value += 2 + power + Math.Max(0, bearer.GetEffectiveToughness());
        return value;
    }

    internal static int Activations(Permanent bearer, ContinuousEffectsService effects, bool excludesMana, bool alreadyAttached)
    {
        var nonmana = alreadyAttached || !effects.HasActivationRestriction(bearer);
        var mana = !excludesMana && (alreadyAttached || !effects.HasActivationRestriction(bearer, isManaAbility: true));
        var value = 0;
        foreach (var ability in bearer.Abilities)
        {
            value = Math.Max(value, ability switch
            {
                IManaAbility => mana ? 10 : 0,
                LoyaltyAbility when nonmana => 16,
                IActivatedAbility when nonmana => 8,
                _ => 0,
            });
        }
        return value;
    }

    internal static bool HasCrew(Permanent permanent) =>
        permanent.Abilities.OfType<ActivatedAbility>()
            .Any(ability => ability.Definition is ActivatedAbilityDef { Effect: EffectDef.BecomeCrewed });
}
