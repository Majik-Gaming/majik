using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Targeting;

namespace Majik.Core.Players.Agents;

/// <summary>Public player facts read by a live or projected static ability (CR 109.5, 611.3a).</summary>
internal static class StaticPlayerPolicy
{
    internal static GrantMutation Reads(Selector selector) => selector switch
    {
        SourceSelector source => Reads(source.Filter),
        AttachedToSelector attached => Reads(attached.Filter),
        ZoneSelector zone => Reads(zone.Filter),
        _ => GrantMutation.None,
    };

    internal static GrantMutation Reads(ObjectFilter filter) => filter switch
    {
        ObjectFilter.And(var left, var right) => Reads(left) | Reads(right),
        ObjectFilter.Or(var left, var right) => Reads(left) | Reads(right),
        ObjectFilter.Not(var inner) => Reads(inner),
        ObjectFilter.SourceMatches(var inner) => Reads(inner),
        ObjectFilter.ReadAs(_, var inner) => Reads(inner),
        ObjectFilter.PlayerCount { Condition.Measure: ConditionDef.CountMeasure.Hand } => GrantMutation.Hand,
        ObjectFilter.PlayerCount { Condition.Measure: ConditionDef.CountMeasure.Life } => GrantMutation.Life,
        ObjectFilter.PlayerCount { Condition.Measure: ConditionDef.CountMeasure.Poison } or ObjectFilter.YouHavePoison => GrantMutation.Poison,
        ObjectFilter.TurnCountAtLeast { Count.Fact: QuantityDef.TurnFact.CardsDrawn } => GrantMutation.Draws,
        ObjectFilter.TurnCountAtLeast { CanProject: true } or ObjectFilter.NoSpellCastByYouThisTurn => GrantMutation.SpellsCast,
        ObjectFilter.YouHoldTheBlessing => GrantMutation.Blessing,
        ObjectFilter.YouHoldTheCrown => GrantMutation.Monarch,
        ObjectFilter.YouCompletedDungeon => GrantMutation.Dungeon,
        ObjectFilter.YouHoldInitiative => GrantMutation.Initiative,
        _ => GrantMutation.None,
    };

    internal static BoardPlayer StartTurn(BoardPlayer player)
    {
        var next = player with { SpellsCastThisTurn = 0 };
        return player is BoardPlayerFacts
            ? new BoardPlayerFacts(next, player.HandSize, player.PoisonCounters, 0, 0, 0)
            : next;
    }

    /// <summary>Apply public damage results together before reading the regular damage step (CR 510.2, 510.4).</summary>
    internal sealed class DamageFacts
    {
        private readonly Dictionary<PlayerRef, (int Life, int Poison)> _changes = [];

        internal bool Changed => _changes.Count > 0;

        internal void Add(Player? controller, Player? damaged, int amount, bool lifelink, bool infect, int toxic = 0)
        {
            if (amount <= 0) return;
            if (lifelink && controller is not null) Adjust(controller.Ref, amount, 0);
            if (damaged is not null) Adjust(damaged.Ref, infect ? 0 : -amount, toxic + (infect ? amount : 0));
        }

        private void Adjust(PlayerRef reference, int life, int poison)
        {
            var delta = _changes.GetValueOrDefault(reference);
            _changes[reference] = (delta.Life + life, delta.Poison + poison);
        }

        internal BoardPlayer Apply(BoardPlayer player)
        {
            if (!_changes.TryGetValue(player.Ref, out var delta)) return player;
            var next = player with { Life = player.Life + delta.Life };
            if (delta.Poison == 0) return next;
            return new BoardPlayerFacts(next with { Poisoned = true }, player.HandSize, player.PoisonCounters + delta.Poison,
                player.CardsDrawnThisTurn, player.InstantOrSorcerySpellsCastThisTurn, player.NoncreatureSpellsCastThisTurn);
        }
    }
}
