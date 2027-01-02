using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Game;
using Majik.Core.Players;

namespace Majik.Core.Players.Agents;

/// <summary>Use goad to send an opponent's attacker at a different opponent.</summary>
public static class GoadTargetPolicy
{
    internal static int Value(GameContext context, Player self, Permanent creature) =>
        Value(self, creature, context.AllPlayers);

    internal static int Value(Player self, Permanent creature, IReadOnlyList<Player> players, int? powerOverride = null,
        bool alreadyAttached = false)
    {
        if (self.Game is not { } game || creature.Controller is not { } controller
            || !game.AreOpponents(self.Id, controller.Id) || !alreadyAttached && game.IsGoadedBy(self, creature)) return 0;
        var effects = game.Services.Effects;
        var restrictions = game.Services.AttackRestrictions;
        var power = powerOverride ?? creature.CombatDamagePower();
        if (power <= 0 || BlockLegality.DefenderStopsAttack(creature, effects)
            || CombatDeclarationRules.ForbiddenToAttack(creature, effects)) return 0;

        var defenders = CombatDeclarationRules.LegalDefenders(controller, players);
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
        if (self.Game is null) return null;
        var (printed, slot) = request.Effect is { } effect ? (effect, request.InstructionSlot ?? request.RequirementIndex)
            : TargetEffect.PlayerInstruction(context, request);
        if (printed?.GoadsTarget(slot) != true) return null;
        var ranked = request.LegalCandidates.Select(candidate => (Candidate: candidate, Value: candidate switch
        {
            Permanent creature => Value(context, self, creature),
            // Goading the bot's own creatures would force them to attack this turn (CR 701.15b).
            Player player when player == self => int.MinValue,
            Player player => player.Zones.Battlefield.CardsView.OfType<Permanent>()
                .Where(card => card.IsEffectivelyCreature()).Sum(card => Value(context, self, card)),
            _ => 0,
        })).OrderByDescending(choice => choice.Value).ToArray();
        var wanted = ranked.Count(choice => choice.Value > 0);
        return ranked.Take(Math.Clamp(wanted, request.MinTargets, request.MaxTargets))
            .Select(choice => choice.Candidate).ToArray();
    }
}
