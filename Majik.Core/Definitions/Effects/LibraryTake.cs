using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Players;

namespace Majik.Core.Definitions;

/// <summary>A spell or ability that is not resolving, as far as it says how many cards leave a library by drawing or
/// milling (CR 121.1, 701.17a): who controls it, its source, the announced X and the players its targets name. <paramref name="DrawsOnly"/> leaves the mills out: only a
/// draw from an empty library loses the game (CR 704.5b).</summary>
public sealed record LibraryTakeProbe(Player Controller, ICard Source, int X, GameContext? Game,
    IReadOnlyList<Player> Targeted, bool DrawsOnly = false)
{
    /// <summary>The source is a permanent card or spell that is not on the battlefield yet, and what is asked is its ability
    /// for entering: a count of the battlefield has it, unless it is of others (CR 603.6a, 608.2h).</summary>
    public bool Entering { get; init; }

    /// <summary>"That player": who the event of the trigger would name (CR 603.2); null when no firing is supposed.</summary>
    public Player? TriggeringPlayer { get; init; }

    /// <summary>The payment being considered now (CR 118.12). Other offers can still be declined.</summary>
    internal EffectDef.MayPay? PayingFor { get; init; }

    /// <summary>The public amount a pending trigger received from its event.</summary>
    public int? TriggeringAmount { get; init; }

    /// <summary>The publicly committed mana total of the cast that fired the ability.</summary>
    public int? TriggeringCastManaSpent { get; init; }

    /// <summary>The types of the cards a graveyard exile would count for the instruction being judged (CR 608.2h).</summary>
    internal ReadOnlyMemory<uint> ExiledGraveyardTypes { get; init; }

    internal int ExpectedHandExiles { get; init; }

    internal int? RevealedManaValue { get; init; }

    // Every slot names the same players: an instruction here reads only players from a slot.
    private const int Slots = 4;

    internal EffectContext Context() => new EffectContext(ResolutionContext.For(Controller, agent: null, Game,
        [.. Enumerable.Range(0, Slots).Select(IReadOnlyList<object> (_) => [.. Targeted])],
        chosenX: X, sourceCard: Source) with
        {
            SourceIsEntering = Entering,
            TriggeringAmount = TriggeringAmount,
            TriggeringCastManaSpent = TriggeringCastManaSpent,
            TriggeringPlayer = TriggeringPlayer,
        }, Source).WithExiledGraveyard(ExiledGraveyardTypes).WithExiledFromHand(ExpectedHandExiles);
}

public abstract partial record EffectDef
{
    /// <summary>How many cards resolving this would take from <paramref name="player"/>'s library by a draw or a mill it
    /// must make (CR 121.2, 701.17a), read as <see cref="Resolve"/> reads its counts (CR 608.2h). An offer the player may
    /// decline is 0 here: it is judged when it is asked. Replacements are not applied.</summary>
    public virtual int CardsTakenFromLibrary(LibraryTakeProbe probe, Player player) => 0;

    /// <summary>Whether resolving this would make <paramref name="player"/> draw from an empty library, or mill the last of
    /// it, so that the next draw loses the game (CR 704.5b). A mill takes at most what is there (CR 701.17b), so it never
    /// counts more than the library; one of a library that is already empty changes nothing.</summary>
    internal bool EmptiesLibrary(LibraryTakeProbe probe, Player player)
    {
        var left = player.Zones.Library.Count;
        var taken = CardsTakenFromLibrary(probe, player);
        return taken > left
            || taken == left && taken > CardsTakenFromLibrary(probe with { DrawsOnly = true }, player);
    }
}
