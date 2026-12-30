using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Rules;

namespace Majik.Core.Players.Agents.BotPolicies;

/// <summary>Both bots choose targets for one batch using the damage of the prompted slot and the visible board.</summary>
internal sealed class SimultaneousDamageTargets() : TargetChoice(71, strategy: 81)
{
    internal override IReadOnlyList<object>? Pick(GameContext game, Player self, TargetRequest request,
        ref object? aim, IEnumerable<object>? ranked)
    {
        if (request.CopyRetarget is not null
            || request.Effect is not (EffectDef.DealDamageTogether or EffectDef.InsteadIf { Usually: EffectDef.DealDamageTogether })
            || TargetEffect.OfRequest(game, self, request) is not { Damage: > 0 } hit) return null;
        // Keep only as many scores as this slot may pick (CR 601.2c).
        var capacity = Math.Min(request.MaxTargets, request.LegalCandidates.Count);
        var kept = new List<(object Target, int Score)>(capacity);
        foreach (var candidate in request.LegalCandidates)
        {
            var score = Score(self, candidate, hit.Damage);
            var at = kept.Count;
            while (at > 0 && kept[at - 1].Score < score) at--;
            if (at >= capacity) continue;
            if (kept.Count == capacity) kept.RemoveAt(capacity - 1);
            kept.Insert(at, (candidate, score));
        }

        return [.. kept.Where((entry, index) => index < request.MinTargets || entry.Score > 0).Select(entry => entry.Target)];
    }

    private static int Score(Player self, object target, int amount) => target switch
    {
        Player player when ContextOpponents.AreOpposed(self, player) =>
            LifePayment.IsLethal(player, amount) ? 100 : 10,
        Permanent permanent when (permanent.Controller ?? permanent.Owner) is { } controller
            && ContextOpponents.AreOpposed(self, controller) =>
                DividedDamagePolicy.Finish(permanent) is { } lethal && lethal <= amount ? 30 : 0,
        Permanent => -1,
        _ => -2,
    };
}
