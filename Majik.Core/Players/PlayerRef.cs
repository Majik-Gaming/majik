namespace Majik.Core.Players;

/// <summary>
/// A player, named by value: the player's <see cref="Player.Id"/>. The same in
/// a simulated copy of the game, so data that names a player (a continuous
/// effect's controller, a board snapshot) holds for the copy too. Take one with
/// <see cref="Player.Ref"/>.
/// </summary>
public readonly record struct PlayerRef(Guid Id)
{
    /// <summary>The defending player of the pair being judged (CR 508.5).</summary>
    internal static PlayerRef DefendingPlayer { get; } = new(Guid.Empty) { IsDefendingPlayer = true };

    private bool IsDefendingPlayer { get; init; }
}
