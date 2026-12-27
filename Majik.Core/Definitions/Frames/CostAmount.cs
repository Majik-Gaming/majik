using System.Numerics;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using DomainRules = Majik.Core.Rules.Domain;

namespace Majik.Core.Definitions;

/// <summary>Which of a turn's cast spells a modifier counts.</summary>
public enum CostSpellHistory { Any, InstantOrSorcery, Creature }

/// <summary>A live quantity that scales a cost modifier (CR 601.2f).</summary>
public abstract record CostAmount
{
    private protected CostAmount() { }

    internal abstract int Read(ICard spell, Player caster, IEnumerable<Player>? players);

    internal static IEnumerable<Player> RequirePlayers(ICard spell, IEnumerable<Player>? players) =>
        players ?? throw new InvalidOperationException($"Pricing {spell.Name} requires the player roster.");

    /// <summary>The spells of a kind the caster has cast this turn, before the one being priced
    /// (CR 601.2f, 601.2i; countered ones included). With <see cref="Exactly"/> or
    /// <see cref="AtLeast"/> it is one when the count passes and zero otherwise.</summary>
    internal sealed record SpellsCast(CostSpellHistory History, int? AtLeast = null, int? Exactly = null) : CostAmount
    {
        internal override int Read(ICard spell, Player caster, IEnumerable<Player>? players)
        {
            var count = History switch
            {
                CostSpellHistory.Any => caster.SpellsCastThisTurn,
                CostSpellHistory.InstantOrSorcery => caster.InstantAndSorcerySpellsCastThisTurn,
                _ => Creatures(spell, caster),
            };
            if (Exactly is { } exactly) return count == exactly ? 1 : 0;
            return AtLeast is { } minimum ? (count >= minimum ? 1 : 0) : count;
        }

        private static int Creatures(ICard spell, Player caster)
        {
            var turn = caster.Game?.Services.TurnState
                ?? throw new InvalidOperationException($"Pricing {spell.Name} requires the turn's history.");
            return turn.SpellsCastByPlayer(caster) - turn.NoncreatureSpellsCastByPlayer(caster);
        }
    }

    /// <summary>The cards the caster has discarded this turn (CR 701.9a). Cycling discards the card
    /// it is activated from (CR 702.29a), so "cycled or discarded" is this count and a cycled card
    /// is counted once.</summary>
    internal sealed record CardsDiscarded : CostAmount
    {
        internal override int Read(ICard spell, Player caster, IEnumerable<Player>? players) =>
            caster.Game?.Services.TurnState.DiscardsByPlayer(caster)
            ?? throw new InvalidOperationException($"Pricing {spell.Name} requires the turn's history.");
    }

    /// <summary>Distinct opponents the caster declared attacks against this turn (CR 508.6, 800.4i).</summary>
    internal sealed record OpponentsAttackedThisTurn : CostAmount
    {
        private static readonly QuantityDef.OpponentsAttackedThisTurn Count = new();

        internal override int Read(ICard spell, Player caster, IEnumerable<Player>? players) => Count.For(caster);
    }

    internal sealed record BasicLandTypes : CostAmount
    {
        internal override int Read(ICard spell, Player caster, IEnumerable<Player>? players) => DomainRules.CountTypes(caster);
    }

    internal sealed record GraveyardCardTypes : CostAmount
    {
        internal override int Read(ICard spell, Player caster, IEnumerable<Player>? players)
        {
            var cards = caster.Zones.Graveyard.CardsView;
            uint seen = 0;
            for (var i = 0; i < cards.Count; i++)
                if (cards[i].InstanceId != spell.InstanceId)
                    seen |= CardTypeRules.Mask(CurrentCharacteristics.Types(cards[i]));
            return BitOperations.PopCount(seen);
        }
    }

    // One conjunction applies once, and each operand keeps its own filter (CR 601.2f).
    internal sealed record Both(CostAmount Left, CostAmount Right) : CostAmount
    {
        internal override int Read(ICard spell, Player caster, IEnumerable<Player>? players) =>
            Left.Read(spell, caster, players) != 0 && Right.Read(spell, caster, players) != 0 ? 1 : 0;
    }

    internal sealed record Sum(CostAmount Left, CostAmount Right) : CostAmount
    {
        internal override int Read(ICard spell, Player caster, IEnumerable<Player>? players) =>
            Left.Read(spell, caster, players) + Right.Read(spell, caster, players);
    }

    // CR 102.2. An opponent can satisfy the condition even when another opponent does not.
    internal sealed record OpponentWithout(CostZoneAmount Presence) : CostAmount
    {
        internal override int Read(ICard spell, Player caster, IEnumerable<Player>? players)
        {
            foreach (var player in RequirePlayers(spell, players))
                if (!ReferenceEquals(player, caster) && !player.HasLost && Presence.Read(spell, player, players) == 0)
                    return 1;
            return 0;
        }
    }
}
