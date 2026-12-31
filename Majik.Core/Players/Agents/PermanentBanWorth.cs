using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.CardText.Families;
using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Combat;
using Majik.Core.Costs;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Rules;
using Majik.Core.StateMachine;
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

    internal static bool IsTapBan(IActivatedAbility ability) =>
        ability is ActivatedAbility { Definition: ActivatedAbilityDef { Effect: var effect } }
        && TurnProhibitionActivationFamily.IsTapBan(effect);

    internal static bool HasCombatWindow(GameContext game) => game.ActivePlayer == game.Self
        ? game.CurrentPhase == StepStateType.DeclareAttackers && game.Combat?.Attacks.Count > 0
        : game.CurrentPhase == StepStateType.BeginningOfCombat;

    internal static int TapThisTurn(GameContext game, Permanent bearer)
    {
        if (bearer.Controller is not { } controller || !ContextOpponents.AreOpposed(game.Self, controller)
            || bearer.ActiveEffects is not { } effects) return 0;

        if (game.ActivePlayer == game.Self && game.CurrentPhase == StepStateType.DeclareAttackers
            && game.Combat is { } combat && CombatStatus.AttackingCreatures(game.Self).Any(attacker =>
                combat.DefendingPlayerOf(attacker) == controller && BlockLegality.CanBlock(bearer, attacker, effects)))
            return 2 + Math.Max(0, bearer.GetEffectivePower()) + Math.Max(0, bearer.GetEffectiveToughness());

        if (game.ActivePlayer != controller) return 0;
        if (game.CurrentPhase == StepStateType.BeginningOfCombat && BlockLegality.CanAttack(bearer, out _, effects)
            && OpponentThreat.CanAttackSeat(bearer, game.Self, afterCleanup: false))
            return OpponentThreat.AttackDamage(bearer);

        // Sorcery-speed loyalty activations are exposed only during the controller's main phase.
        if (game.CurrentPhase is StepStateType.PreCombatMain or StepStateType.PostCombatMain
            && bearer.Abilities.OfType<LoyaltyAbility>().Any(ability => ability.CanActivate())) return 8;
        return 0;
    }

    internal static int Untap(Permanent bearer, Player controller, ContinuousEffectsService effects,
        bool canAttack, int power, bool alreadyAttached)
    {
        if (!alreadyAttached && effects.PreventsUntapDuringStep(bearer)) return 0;
        var value = canAttack ? 2 + power : 0;
        if (EffectiveManaAbilities.For(bearer, effects, controller).Any(mana => mana.TapsAsCost
                && !ActivatedAbilityRestrictions.IsManaAbilityRestricted(mana))
            || bearer.Abilities.OfType<ActivatedAbility>().Any(ability =>
                ability.Costs.Any(cost => cost is AdditionalCost { CostType: AdditionalCostType.Tap } tap && tap.Permanent == bearer)
                && !ActivatedAbilityRestrictions.IsActivatedAbilityRestricted(ability)))
            value += 6;
        return bearer.IsTapped ? value : (value + 1) / 2;
    }

    internal static bool HasCrew(Permanent permanent) =>
        permanent.Abilities.OfType<ActivatedAbility>()
            .Any(ability => ability.Definition is ActivatedAbilityDef { Effect: EffectDef.BecomeCrewed });
}
