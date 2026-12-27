using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Players;

namespace Majik.Core.Players.Agents;

/// <summary>Use optional goad to send an opponent's attacker at a different opponent.</summary>
public static class GoadTargetPolicy
{
    /// <summary>Returns the picks for an optional goad instruction, or null for other requests.</summary>
    public static IReadOnlyList<object>? Pick(GameContext context, Player self, TargetRequest request)
    {
        if (request.MinTargets != 0 || request.Effect is not EffectDef.Goad { Who: Affected.Target target }
            || target.Slot != request.RequirementIndex || self.Game is not { } game) return null;

        var players = context.AllPlayers;
        if (players.Count(player => !player.HasLost && game.AreOpponents(self.Id, player.Id)) < 2) return [];
        var effects = game.Services.Effects;
        var restrictions = game.Services.AttackRestrictions;
        Dictionary<Player, IReadOnlyList<object>> defendersByController = [];
        List<(Permanent Creature, int Power)> useful = [];

        foreach (var creature in request.LegalCandidates.OfType<Permanent>())
        {
            var power = creature.CombatDamagePower();
            if (creature.Controller is not { } controller || !game.AreOpponents(self.Id, controller.Id)
                || game.IsGoadedBy(self, creature) || BlockLegality.DefenderStopsAttack(creature, effects)
                || CombatDeclarationRules.ForbiddenToAttack(creature, effects)
                || power <= 0) continue;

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
        }

        return useful.OrderByDescending(candidate => candidate.Power).Take(request.MaxTargets)
            .Select(candidate => (object)candidate.Creature).ToArray();
    }
}
