using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Players;

namespace Majik.Core.Players.Agents;

/// <summary>Use goad to send an opponent's attacker at a different opponent.</summary>
public static class GoadTargetPolicy
{
    // CR 608.2c. The instruction can be an entire effect or one of its ordered steps.
    private static bool Goads(EffectDef? effect, int slot) => effect switch
    {
        EffectDef.Goad { Who: Affected.Target target } => target.Slot == slot,
        EffectDef.KeywordAction { Action: KeywordActionKind.Goad, Subject: Affected.Target target } => target.Slot == slot,
        EffectDef.Sequence sequence => sequence.Steps.Any(step => Goads(step, slot)),
        _ => false,
    };

    internal static int Value(GameContext context, Player self, Permanent creature)
    {
        if (self.Game is not { } game || creature.Controller is not { } controller
            || !game.AreOpponents(self.Id, controller.Id) || game.IsGoadedBy(self, creature)) return 0;
        var effects = game.Services.Effects;
        var restrictions = game.Services.AttackRestrictions;
        var power = creature.CombatDamagePower();
        if (power <= 0 || BlockLegality.DefenderStopsAttack(creature, effects)
            || CombatDeclarationRules.ForbiddenToAttack(creature, effects)) return 0;

        var defenders = CombatDeclarationRules.LegalDefenders(controller, context.AllPlayers);
        var bestRival = -1;
        var bestOther = -1;
        foreach (var defender in CombatDeclarationRules.DefendersFor(creature, defenders, effects))
        {
            if (restrictions.AsksToPay(creature, defender)) continue;
            var score = CombatDeclarationRules.RequirementsObeyed(creature, defender, restrictions, effects);
            if (defender is Player player && player != self && game.AreOpponents(self.Id, player.Id))
                bestRival = Math.Max(bestRival, score + 1);
            else bestOther = Math.Max(bestOther, score + (defender is Player other && other != self ? 1 : 0));
        }
        return bestRival > bestOther ? power : bestOther < 0 ? 0 : -power;
    }

    /// <summary>Returns the picks for an optional goad or a mandatory goad pair, or null for other requests.</summary>
    public static IReadOnlyList<object>? Pick(GameContext context, Player self, TargetRequest request)
    {
        if (!Goads(request.Effect, request.RequirementIndex) || self.Game is null) return null;
        var ranked = request.LegalCandidates.OfType<Permanent>()
            .Select(creature => (Creature: creature, Value: Value(context, self, creature)))
            .OrderByDescending(choice => choice.Value).ToArray();
        var wanted = ranked.Count(choice => choice.Value > 0);
        return ranked.Take(Math.Clamp(wanted, request.MinTargets, request.MaxTargets))
            .Select(choice => (object)choice.Creature).ToArray();
    }
}
