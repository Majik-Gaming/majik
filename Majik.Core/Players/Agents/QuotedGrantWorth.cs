using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Layers;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;

namespace Majik.Core.Players.Agents;

/// <summary>
/// Whether a quoted ability given until end of turn does something for the bot on one of its own creatures before it is
/// gone (CR 514.2), read from the given ability alone, for every bot.
/// <list type="bullet">
///   <item>One that triggers on the creature's death is kept for a creature that is about to die (CR 603.10a).</item>
///   <item>One that triggers on its combat damage is for an attacker nothing blocks; one that triggers on its attack is
///   given before the attack.</item>
///   <item>An activated ability is for a creature that can pay for it now (CR 302.6) and has something of another
///   player's to aim at.</item>
///   <item>A mana ability is not given: the bots do not plan mana from a spell they have yet to cast.</item>
/// </list>
/// </summary>
internal static class QuotedGrantWorth
{
    internal static bool Serves(Permanent creature, AbilityDef given, GameContext game)
    {
        if (creature.Controller != game.Self || !creature.IsEffectivelyCreature()) return false;
        return given switch
        {
            TriggeredAbilityDef { When: TriggerDef.DiesSelf } => AboutToDie(creature, game),
            TriggeredAbilityDef { When: TriggerDef.CombatDamageSelf } => Connects(creature, game),
            TriggeredAbilityDef { When: TriggerDef.AttacksSelf } => CanStillAttack(creature, game),
            ActivatedAbilityDef ability => CanPay(creature, ability) && HasAnOpposingTarget(creature, ability, game),
            _ => false,
        };
    }

    // CR 113.8. A group that holds another player's creatures gives them the ability too.
    internal static bool OtherSideGainsMore(Affected who, AbilityDef given, IEnumerable<Permanent> reached, Player self)
    {
        if (who is not Affected.Each || given is not ActivatedAbilityDef ability) return false;
        var balance = 0;
        foreach (var permanent in reached)
            if (permanent.IsEffectivelyCreature() && CanPay(permanent, ability))
                balance += permanent.Controller == self ? 1 : -1;
        return balance <= 0;
    }

    private static bool CanPay(Permanent creature, ActivatedAbilityDef ability) =>
        !ability.Costs.Any(static cost => cost is CostDef.TapSelf)
        || !creature.IsTapped && SummoningSicknessTapGate.CanTapForAbility(creature);

    private static bool HasAnOpposingTarget(Permanent creature, ActivatedAbilityDef ability, GameContext game)
    {
        if (ability.Targets is not [var target]) return false;
        foreach (var candidate in TargetEvaluator.Candidates(target, game, new TargetChooser(game.Self, creature)))
            if (candidate is Permanent permanent ? permanent.Controller != game.Self : candidate is Player player && player != game.Self)
                return true;
        return false;
    }

    // An opposing spell or ability that destroys or damages it waits on the stack, or it loses its fight (CR 704.5g, 704.5h).
    private static bool AboutToDie(Permanent creature, GameContext game)
    {
        if (CombatAbilities.HasIndestructible(creature)) return false;
        if (TurnChangePolicy.ThreatenedOnTheStack(creature, untargetable: false, indestructible: true, game.Self, game)) return true;
        if (game.CurrentPhase != StepStateType.DeclareBlockers || CombatStatus.Of(game.Self) is not { CombatDamageDealt: false } combat)
            return false;
        var damage = 0;
        foreach (var other in combat.BlockersOf(creature).Concat(combat.AttackersBlockedBy(creature)))
        {
            if (other.Controller == game.Self || other.GetEffectivePower() <= 0) continue;
            if (CombatAbilities.HasKeyword(other, "Deathtouch")) return true;
            damage += other.GetEffectivePower();
        }
        return damage > 0 && damage >= creature.GetEffectiveToughness() - creature.MarkedDamage;
    }

    private static bool Connects(Permanent creature, GameContext game) =>
        game.CurrentPhase == StepStateType.DeclareBlockers && creature.GetEffectivePower() > 0
        && CombatStatus.Of(game.Self) is { CombatDamageDealt: false } combat && combat.IsUnblocked(creature);

    private static bool CanStillAttack(Permanent creature, GameContext game) =>
        game.Self == game.ActivePlayer && game.CanPrepareForCombat
        && CombatDeclarationRules.AttackerReason(creature, game.Self, game.Self.Game?.Services.Effects) is null;
}
