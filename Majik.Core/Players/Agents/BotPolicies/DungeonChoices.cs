using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Decisions;
using Majik.Core.Dungeons;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Targeting;

namespace Majik.Core.Players.Agents.BotPolicies;

/// <summary>Scores the immediate public effects of legal dungeon entrances and exits (CR 701.49).</summary>
internal static class DungeonChoices
{
    internal sealed record Offer(string Text, DungeonRoomDefinition Room);

    internal static IReadOnlyList<int> Pick(ChooseOption question, IReadOnlyList<Offer> offers)
    {
        var best = 0;
        var value = Worth(offers[0].Room, question.For, question.Context.View, givesUp: null);
        for (var i = 1; i < offers.Count; i++)
        {
            var next = Worth(offers[i].Room, question.For, question.Context.View, givesUp: null);
            if (next < value || next == value && string.CompareOrdinal(offers[i].Text, offers[best].Text) >= 0) continue;
            best = i;
            value = next;
        }
        return [best];
    }

    internal static int VentureWorth(GameContext view, VentureQuality quality, Func<Permanent, bool>? givesUp)
    {
        var player = view.Self;
        if (player.Game?.MayVenture(player) != true) return 0;
        var best = 0;
        if (player.Venture.Current is { OnBottommostRoom: false } dungeon)
        {
            foreach (var exit in dungeon.Definition.Rooms[dungeon.Room].LeadsTo)
                best = Math.Max(best, Worth(dungeon.Definition.Rooms[exit], player, view, givesUp));
            return best;
        }
        if (player.Venture.Current is not null) best = 2; // Completing the current dungeon is itself a reward.
        foreach (var outside in player.Venture.OutsideTheGame)
            if (outside.IsUndercity == (quality == VentureQuality.Undercity))
                best = Math.Max(best, Worth(outside.Rooms[0], player, view, givesUp));
        return best;
    }

    /// <summary>What a hit that takes the initiative is worth beside its damage: a venture now and one each upkeep.</summary>
    internal const int InitiativeValue = 4;

    internal static Player? InitiativePrey(Player attacker) =>
        attacker.Game?.Initiative is { } holder && ContextOpponents.AreOpposed(attacker, holder) ? holder : null;

    internal static double InitiativeReward(Player defender, IReadOnlyList<AttackerDeclaration> attacks)
    {
        foreach (var attack in attacks)
            if (AttackRewardPolicy.CanHitPlayerUnblocked(attack.Attacker, defender)) return InitiativeValue;
        return 0;
    }

    private static int Worth(DungeonRoomDefinition room, Player player, GameContext? view, Func<Permanent, bool>? givesUp)
    {
        if (room.Targets is [var target])
        {
            if (view is null) return 0;
            var best = -1;
            foreach (var choice in TargetEvaluator.Candidates(target.Spec, view, new TargetChooser(player)))
            {
                if (choice is Permanent permanent && givesUp?.Invoke(permanent) == true) continue;
                var controller = choice as Player ?? (choice as Permanent)?.Controller;
                var helps = target is DungeonTargetRequest { Polarity: TargetPolarity.Beneficial };
                if (controller is not null && ContextOpponents.AreOpposed(player, controller) != helps)
                    best = Math.Max(best, room.RewardValue);
            }
            return best;
        }
        return room.Reward switch
        {
            DungeonReward.Draw => player.Zones.Library.Count > room.RewardValue ? room.RewardValue * 3 : -1,
            DungeonReward.Library => player.Zones.Library.Count > 0 ? room.RewardValue : 0,
            DungeonReward.Life => player.LifeTotal <= 5 ? room.RewardValue * 2 : room.RewardValue,
            DungeonReward.SymmetricLoss => player.LifeTotal <= 4 ? -2 : 1,
            DungeonReward.Sacrifice => player.Zones.Battlefield.Count > 0 || player.Zones.Hand.Count > 0 ? -2 : 0,
            _ => room.RewardValue,
        };
    }
}
