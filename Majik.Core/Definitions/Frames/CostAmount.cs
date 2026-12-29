using Majik.Core.Cards;
using Majik.Core.Players;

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

}
