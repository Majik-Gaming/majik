using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Game;

namespace Majik.Core.Players.Agents;

/// <summary>Values mandatory token rewards for attacking a player (CR 508.3b, 508.6) from visible abilities.</summary>
public static class AttackRewardPolicy
{
    /// <summary>One reward per ability on a directly attacked player, regardless of the number of attackers.</summary>
    public static IReadOnlyDictionary<Player, double>? ByDefender(GameContext ctx, Player attacker)
    {
        Dictionary<Player, double>? rewards = null;
        for (var seatIndex = 0; seatIndex < ctx.AllPlayers.Count; seatIndex++)
        {
            var battlefield = ctx.AllPlayers[seatIndex].Zones.Battlefield.CardsView;
            for (var cardIndex = 0; cardIndex < battlefield.Count; cardIndex++)
            {
                if (battlefield[cardIndex] is not Permanent
                    { Enchanted: Player defender, Controller: { IsInGame: true } controller } aura
                    || controller != attacker && attacker.Game?.AreOpponents(controller.Id, attacker.Id) != true) continue;
                var worth = Worth(aura);
                if (worth == 0) continue;
                // An opposing Aura's controller gets their own batch even when the attacker gets one.
                if (controller != attacker) worth *= 0.75;
                rewards ??= [];
                rewards[defender] = rewards.GetValueOrDefault(defender) + worth;
            }
        }
        return rewards;
    }

    /// <summary>The host the caster can most readily attack, with threat breaking ties.</summary>
    public static Player? HostForCast(GameContext ctx, Player caster, TargetRequest request)
    {
        if (request.Description is not ("target player" or "target opponent") || request.MaxTargets != 1
            || ctx.Stack.BeingCast.LastOrDefault(cast => cast.Caster == caster)?.Card is not Permanent source
            || Worth(source) == 0) return null;
        return PickHost(caster, request.LegalCandidates.OfType<Player>());
    }

    private static Player? PickHost(Player caster, IEnumerable<Player> candidates)
    {
        Player? bestHost = null;
        var bestRank = (Blockers: int.MaxValue, Threat: double.PositiveInfinity);
        foreach (var candidate in candidates)
        {
            if (caster.Game?.AreOpponents(caster.Id, candidate.Id) != true) continue;
            var rank = (candidate.Zones.Battlefield.CardsView.Creatures().Count(card => !card.IsTapped),
                -OpponentThreat.Score(caster, candidate));
            if (bestHost is not null && bestRank.CompareTo(rank) <= 0) continue;
            bestHost = candidate;
            bestRank = rank;
        }
        return bestHost;
    }

    private static double Worth(Permanent aura)
    {
        double worth = 0;
        foreach (var ability in aura.EffectiveAbilities)
            if (ability is TriggeredAbility
                {
                    Definition:
                    {
                        When: TriggerDef.PlayerAttacks { AgainstEnchantedPlayer: true },
                        Effect: EffectDef.AttackedPlayerRewards reward, Optional: false, If: null,
                    },
                })
                worth += reward.Creation is EffectDef.CreateCreatureTokens ? 2 : 1;
        return worth;
    }
}
