using System.Numerics;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using DomainRules = Majik.Core.Rules.Domain;

namespace Majik.Core.Definitions;

/// <summary>A live quantity used by a spell's own cost modifier (CR 601.2f).</summary>
public abstract record CostAmount
{
    private protected CostAmount() { }

    internal abstract int Read(ICard spell, Player caster, IEnumerable<Player>? players);

    internal static IEnumerable<Player> RequirePlayers(ICard spell, IEnumerable<Player>? players) =>
        players ?? throw new InvalidOperationException($"Pricing {spell.Name} requires the player roster.");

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
                    seen |= CardTypeRules.Mask(CurrentTypes.Types(cards[i]));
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
