using Majik.Core.Players;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>Whether resolving this could take life from a player, by loss or by damage (CR 119.2, 119.3): read before
    /// <see cref="LifeChange"/>, so a spell that takes none costs nothing to judge.</summary>
    public virtual bool TakesLife() => false;

    /// <summary>The life resolving this would give <paramref name="player"/>, negative for what it takes: loss, damage and
    /// gain (CR 119.3, 120.3a), read as <see cref="Resolve"/> reads its counts (CR 608.2h). A gain that might not happen is
    /// left out, a loss that might is counted. Gain instructions include their standing life replacements.</summary>
    public virtual int LifeChange(LibraryTakeProbe probe, Player player) => 0;

    /// <summary>The life cost to a player of an unconditional watched-damage instruction.</summary>
    internal virtual int WatchedDamageLifeCost(Player player, Player controller, Player? namedController,
        Player? namedPlayer, int damage) => 0;

    /// <summary>Whether this instruction only offers a life gain that has no value to the deciding player.</summary>
    internal virtual bool OnlyGainsInVain(Player self, EffectContext? resolving) => false;

    /// <summary><paramref name="amount"/> as <see cref="LifeChange"/> reads it: a printed number needs no context.</summary>
    private static int LifeAmount(LibraryTakeProbe probe, QuantityDef amount) =>
        Math.Max(0, amount is QuantityDef.Fixed printed ? printed.Value : amount.Evaluate(probe.Context()));
}
