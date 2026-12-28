using Majik.Core.Definitions.Metadata;

namespace Majik.Core.Players;

/// <summary>
/// A player, named by value: the player's <see cref="Player.Id"/>. The same in
/// a simulated copy of the game, so data that names a player (a continuous
/// effect's controller, a board snapshot) holds for the copy too. Take one with
/// <see cref="Player.Ref"/>.
/// </summary>
[DefinitionScalar]
public readonly record struct PlayerRef([property: DefinitionDerived("Definition data has only the defending-player sentinel.")] Guid Id)
{
    // CR 102.2–4. The same value comparison applies to a live game and a captured board.
    internal static bool AreOpposed(Guid first, Guid second, IReadOnlyDictionary<Guid, int>? teams) =>
        first != second && (teams is null
            || !teams.TryGetValue(first, out var team)
            || !teams.TryGetValue(second, out var other) || team != other);

    /// <summary>The defending player of the pair being judged (CR 508.5).</summary>
    internal static PlayerRef DefendingPlayer { get; } = new(Guid.Empty) { IsDefendingPlayer = true };

    [DefinitionConstructor]
    private static PlayerRef FromDefinition(string symbol) =>
        symbol == nameof(DefendingPlayer) ? DefendingPlayer
            : throw new ArgumentException("Expected the symbolic defending player.", nameof(symbol));

    [DefinitionMember]
    private string Symbol => this == DefendingPlayer ? nameof(DefendingPlayer)
        : throw new ArgumentException("Only the symbolic defending player belongs in a definition.");

    [DefinitionDerived("Only the defending-player symbol reconstructs a definition player.")]
    private bool IsDefendingPlayer { get; init; }
}
