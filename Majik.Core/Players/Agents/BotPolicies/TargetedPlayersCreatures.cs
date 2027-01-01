using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Rules;

namespace Majik.Core.Players.Agents.BotPolicies;

/// <summary>Which player's creatures are dealt the damage: the opponent who loses most by it, never the bot itself while
/// another is legal (CR 115.1, 608.2h). A direct hit on the same target that wins comes first.</summary>
internal sealed class TargetedPlayersCreatures() : TargetChoice(68, strategy: 78)
{
    internal override IReadOnlyList<object>? Pick(GameContext game, Player self, TargetRequest request,
        ref object? aim, IEnumerable<object>? ranked)
    {
        if (request.CopyRetarget is not null || Held(request.Effect, request.RequirementIndex) is not var (held, dealt, direct))
            return null;
        object? best = null;
        var score = (Opposed: false, Wins: false, Loss: 0, Threat: 0d);
        foreach (var candidate in request.LegalCandidates)
        {
            if (SweepForecast.ControllerOf(candidate) is not { } player) continue;
            var opposed = ContextOpponents.AreOpposed(self, player);
            var loss = 0;
            foreach (var permanent in SweepForecast.Held(held, player))
                if (DividedDamagePolicy.Finish(permanent) is { } lethal && lethal <= dealt)
                    loss += SacrificeTradePolicy.Value(permanent);
            var found = (opposed, candidate is Player hit && direct > 0 && LifePayment.IsLethal(hit, direct),
                opposed ? loss : -loss, opposed ? OpponentThreat.Score(self, player) : 0d);
            if (best is null || found.CompareTo(score) > 0) (best, score) = (candidate, found);
        }

        return best is null ? null : !score.Opposed && request.MinTargets == 0 ? [] : [best];
    }

    // The group read at this slot, what it is dealt, and what the target itself is dealt in the same sentence.
    private static (Affected.ControlledByTarget Held, int Amount, int Direct)? Held(EffectDef? effect, int slot)
    {
        if (effect is EffectDef.DealDamage { Recipient: Affected.ControlledByTarget alone, Amount.Printed: { } amount })
            return alone.Slot == slot ? (alone, amount, 0) : null;
        return effect is EffectDef.DealDamageTogether
        {
            First: { Recipient: Affected.Target aimed, Amount.Printed: { } direct },
            Second: { Recipient: Affected.ControlledByTarget held, Amount.Printed: { } each },
        } && held.Slot == slot ? (held, each, aimed.Slot == slot ? direct : 0) : null;
    }
}
