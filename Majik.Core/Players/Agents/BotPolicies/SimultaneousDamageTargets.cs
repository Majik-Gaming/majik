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
        // What only the larger hit of the first slot finishes goes first there: the other slots cannot kill it.
        var spared = request.RequirementIndex == 0 ? OtherHit(request.Effect) : null;
        // Keep only as many scores as this slot may pick (CR 601.2c).
        var capacity = Math.Min(request.MaxTargets, request.LegalCandidates.Count);
        var kept = new List<(object Target, (Aim Aim, double Worth) Score)>(capacity);
        foreach (var candidate in request.LegalCandidates)
        {
            var score = Score(self, candidate, hit.Damage, spared);
            var at = kept.Count;
            while (at > 0 && kept[at - 1].Score.CompareTo(score) < 0) at--;
            if (at >= capacity) continue;
            if (kept.Count == capacity) kept.RemoveAt(capacity - 1);
            kept.Insert(at, (candidate, score));
        }

        return [.. kept.Where((entry, index) => index < request.MinTargets || entry.Score.Aim > Aim.Survives).Select(entry => entry.Target)];
    }

    private enum Aim { Friend, Survives, Player, Kill, OnlyThisKills, Win }

    private static int? OtherHit(EffectDef? effect) =>
        effect is EffectDef.DealDamageTogether { Second: { Recipient: Affected.Target { Distributive: true }, Amount: QuantityDef.Fixed other } }
            ? other.Value : null;

    // Equal aims are ordered as every other harm is: the opponent who threatens most, the permanent worth most.
    private static (Aim, double) Score(Player self, object target, int amount, int? otherHit)
    {
        if (target is Player player)
            return !ContextOpponents.AreOpposed(self, player) ? (Aim.Friend, 0)
                : (LifePayment.IsLethal(player, amount) ? Aim.Win : Aim.Player, OpponentThreat.Score(self, player));
        if (target is not Permanent permanent || (permanent.Controller ?? permanent.Owner) is not { } controller
            || !ContextOpponents.AreOpposed(self, controller)) return (Aim.Friend, 0);
        var worth = SacrificeTradePolicy.Value(permanent);
        return DividedDamagePolicy.Finish(permanent) is not { } lethal || lethal > amount ? (Aim.Survives, worth)
            : (lethal > otherHit ? Aim.OnlyThisKills : Aim.Kill, worth);
    }
}
