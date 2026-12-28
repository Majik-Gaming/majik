using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Players;

namespace Majik.Core.Players.Agents;

/// <summary>Use goad to send an opponent's attacker at a different opponent.</summary>
public static class GoadTargetPolicy
{
    // The goad that aims at the slot, alone or as a step of a joined instruction (CR 608.2c).
    private static EffectDef.Goad? Goads(EffectDef? effect, int slot)
    {
        if (effect is EffectDef.Goad { Who: Affected.Target target } goad) return target.Slot == slot ? goad : null;
        if (effect is not EffectDef.Sequence sequence) return null;
        foreach (var step in sequence.Steps)
            if (step is not EffectDef.Sequence && Goads(step, slot) is { } found) return found;
        return null;
    }

    /// <summary>Returns the picks for an optional goad or a mandatory goad pair, or null for other requests.</summary>
    public static IReadOnlyList<object>? Pick(GameContext context, Player self, TargetRequest request)
    {
        if (Goads(request.Effect, request.RequirementIndex) is not { } goad || self.Game is not { } game) return null;

        var mandatory = request.MinTargets == 1 && request.MaxTargets == 1 && goad.IsConditionalPair;
        if (!mandatory && request.MinTargets != 0) return null;

        var players = context.AllPlayers;
        if (!mandatory && players.Count(player => !player.HasLost && game.AreOpponents(self.Id, player.Id)) < 2) return [];
        var effects = game.Services.Effects;
        var restrictions = game.Services.AttackRestrictions;
        Dictionary<Player, IReadOnlyList<object>> defendersByController = [];
        List<(Permanent Creature, int Power)> useful = [];
        Permanent? safest = null;
        var risk = int.MaxValue;

        foreach (var creature in request.LegalCandidates.OfType<Permanent>())
        {
            var power = creature.CombatDamagePower();
            if (creature.Controller is not { } controller || !game.AreOpponents(self.Id, controller.Id)
                || game.IsGoadedBy(self, creature) || BlockLegality.DefenderStopsAttack(creature, effects)
                || CombatDeclarationRules.ForbiddenToAttack(creature, effects)
                || power <= 0)
            {
                KeepSafest(creature, 0);
                continue;
            }

            if (!defendersByController.TryGetValue(controller, out var defenders))
                defendersByController[controller] = defenders = CombatDeclarationRules.LegalDefenders(controller, players);
            var allowed = CombatDeclarationRules.DefendersFor(creature, defenders, effects);
            var bestRival = -1;
            var bestOther = -1;
            foreach (var defender in allowed)
            {
                if (restrictions.AsksToPay(creature, defender)) continue;
                var score = CombatDeclarationRules.RequirementsObeyed(creature, defender, restrictions, effects);
                // CR 701.15b: the new "attacks each combat" applies equally to every defender. Only a player
                // other than the goader earns the extra requirement for where the creature attacks.
                if (defender is Player player && player != self)
                {
                    if (game.AreOpponents(self.Id, player.Id)) bestRival = Math.Max(bestRival, score + 1);
                    else bestOther = Math.Max(bestOther, score + 1);
                }
                else bestOther = Math.Max(bestOther, score);
            }
            if (bestRival > bestOther) useful.Add((creature, power));
            else KeepSafest(creature, bestOther < 0 ? 0 : power);
        }

        // The source is goaded with every legal choice of target. If no target sends damage at
        // another opponent, choose the creature whose forced attack poses the least danger.
        if (mandatory)
        {
            var preferred = useful.Count == 0 ? safest : useful.MaxBy(candidate => candidate.Power).Creature;
            return preferred is null ? null : [preferred];
        }
        return useful.OrderByDescending(candidate => candidate.Power).Take(request.MaxTargets)
            .Select(candidate => (object)candidate.Creature).ToArray();

        void KeepSafest(Permanent creature, int harm)
        {
            if (!mandatory || safest is not null && harm >= risk) return;
            safest = creature;
            risk = harm;
        }
    }
}
