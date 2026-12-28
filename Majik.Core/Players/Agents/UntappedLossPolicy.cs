using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Rules;
using Majik.Core.StateMachine;

namespace Majik.Core.Players.Agents;

/// <summary>Both bots' rule for a creature that costs them life at their end step while it is untapped (CR 513.1, 603.4).
/// Attacking taps it (CR 508.1f). It joins the attack when a defender has nothing that kills it and no opponent could
/// finish the bot meanwhile, or whatever it meets when staying home would take the last life (CR 704.5a).</summary>
public static class UntappedLossPolicy
{
    public static CombatPlan Improve(GameContext context, CombatPlan plan)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(plan);
        if (context.AttackDeclaration is not { } request) return plan;
        List<(Permanent Creature, int Loss)>? home = null;
        for (var i = 0; i < request.Eligible.Count; i++)
        {
            var creature = request.Eligible[i];
            if (LossFrom(creature, context) is > 0 and var loss && !CombatAbilities.HasVigilance(creature)
                && !Attacks(plan, creature)) (home ??= []).Add((creature, loss));
        }
        return home is null ? plan : SendOut(context, request, plan, home);
    }

    private static bool Attacks(CombatPlan plan, Permanent creature)
    {
        for (var i = 0; i < plan.Attackers.Count; i++)
            if (plan.Attackers[i].Attacker == creature) return true;
        return false;
    }

    private static CombatPlan SendOut(GameContext context, AttackRequest request, CombatPlan plan,
        List<(Permanent Creature, int Loss)> home)
    {
        var self = context.Self;
        var waiting = home.Sum(static each => each.Loss);
        var exposed = OpponentThreat.Others(context, self).Any(other => OpponentThreat.CanWinSoon(self, other));
        foreach (var (creature, loss) in home)
        {
            var mustGo = LifePayment.IsLethal(self, waiting);
            if (exposed && !mustGo) continue;
            foreach (var (defender, killers) in request.DefendersFor(creature).OfType<Player>()
                .Select(player => (player, Killers(player, creature))).OrderBy(static each => each.Item2))
            {
                if (killers > 0 && !mustGo) break;
                var candidate = new CombatPlan([.. plan.Attackers, new AttackerDeclaration(creature, defender)]);
                if (request.CostOf(candidate) is not null || request.Check(candidate) is not null) continue;
                plan = candidate;
                waiting -= loss;
                break;
            }
        }
        return plan;
    }

    private static int LossFrom(Permanent creature, GameContext context)
    {
        var loss = 0;
        var abilities = creature.EffectiveAbilities;
        for (var i = 0; i < abilities.Count; i++)
            if (abilities[i] is TriggeredAbility { Definition:
                    {
                        When: TriggerDef.YourStep { Step: StepStateType.End }, Optional: false,
                        If: ConditionDef.SourceTapState { Tapped: false },
                    } frame } && frame.Effect.TakesLife())
                loss -= frame.Effect.LifeChange(new LibraryTakeProbe(context.Self, creature, 0, context, []), context.Self);
        return loss;
    }

    private static int Killers(Player defender, Permanent attacker) =>
        defender.Zones.Battlefield.CardsView.Creatures().Count(blocker => !blocker.IsTapped
            && BlockLegality.CanBlock(blocker, attacker, null)
            && (CombatAbilities.HasDeathtouch(blocker) && blocker.CombatDamagePower() > 0
                || blocker.CombatDamagePower() >= attacker.GetEffectiveToughness() - attacker.MarkedDamage));
}
