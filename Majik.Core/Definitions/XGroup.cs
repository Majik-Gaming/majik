namespace Majik.Core.Definitions;

/// <summary>How an instruction takes a group off the battlefield when X sizes it.</summary>
public enum XGroupTakes
{
    /// <summary>Destroys those with mana value X or less (CR 701.8a).</summary>
    DestroyByManaValue,

    /// <summary>Destroys those with mana value exactly X (CR 701.8a).</summary>
    DestroyByExactManaValue,

    /// <summary>Returns those with mana value X or less to hand.</summary>
    ReturnByManaValue,

    /// <summary>X damage to each, and to <see cref="XGroup.Players"/> (CR 120.3, 704.5g).</summary>
    Damage,

    /// <summary>-X/-X to each creature of the group (CR 704.5f).</summary>
    Shrink,
}

/// <summary>A group an instruction takes off the battlefield, which permanents or how many of them set by the announced X
/// (CR 107.3a): what a bot reads to choose X. Resolution never reads it.</summary>
public readonly record struct XGroup(Affected.Each Each, XGroupTakes Takes, DamagedPlayers Players = DamagedPlayers.None);
