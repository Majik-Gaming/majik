using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.StateMachine;

namespace Majik.Core.Players.Agents;

/// <summary>Values a self-untap from the public board. A repeat on the stack cannot improve an imminent untap,
/// and untapping to produce the same mana is not itself a payoff.</summary>
internal static class UntapWorth
{
    internal static int For(GameContext game, Permanent source)
    {
        if (!source.IsPresentOnBattlefield || !source.IsTapped || source.Controller != game.Self) return 0;
        foreach (var entry in game.Stack.ObjectsTopFirst)
            if (entry is ActivatedAbility { Definition: ActivatedAbilityDef { Effect: EffectDef.Untap { Who: Affected.ThisObject } },
                    Source: Permanent pending } && pending == source)
                return 0;

        if (source.Abilities.OfType<ActivatedAbility>().Any(ability =>
                ability.Definition is ActivatedAbilityDef
                    { Effect: EffectDef.Draw or EffectDef.DealDamage or EffectDef.CreateCreatureTokens }
                && ability.Costs.Any(IsTap) && ability.Costs.All(cost => IsTap(cost) || cost.CanPay(game.Self))
                && ability.CanActivateNow(game) && !ability.IsUsedUpOnTurn(game.TurnNumber)
                && (!source.HasSummoningSickness || CombatAbilities.HasHaste(source))))
            return 2;

        if (!source.IsEffectivelyCreature()) return 0;
        var effects = game.Self.Game?.Services.Effects;
        if (game.ActivePlayer == game.Self)
            return game.CanPrepareForCombat && source.CombatDamagePower() > 0
                && BlockLegality.CanAttackAfterUntap(source, effects) ? 1 : 0;

        return game.CurrentPhase == StepStateType.DeclareAttackers
            && game.Combat is { BlockersDeclared: false } combat
            && combat.AttackingCreatures().Any(attacker => combat.AttackOf(attacker)?.Target.DefendingPlayer == game.Self.Id
                && BlockLegality.CanBlockAfterUntap(source, attacker, effects)) ? 1 : 0;

        static bool IsTap(ICost cost) => cost is AdditionalCost { CostType: AdditionalCostType.Tap };
    }
}
