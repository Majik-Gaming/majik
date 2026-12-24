namespace Majik.Core.Definitions;

/// <summary>The players a damage instruction names beside its permanents: "... and each player" / "... and each
/// opponent" (CR 102.2, 120.1). Only players still in the game are dealt damage (CR 800.4a).</summary>
public enum DamagedPlayers
{
    None,
    Each,
    Opponents,

    /// <summary>Opponents of the resolving ability's controller other than the player named by its firing.</summary>
    OpponentsExceptTriggeringPlayer,

    /// <summary>The resolving ability's controller, "you" (CR 109.5).</summary>
    You,

    /// <summary>The player this attack is against, or the controller of the attacked planeswalker (CR 508.5).</summary>
    DefendingPlayer,
}
