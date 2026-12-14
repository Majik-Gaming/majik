using Majik.Core.Dungeons;

namespace Majik.Core.Players;

/// <summary>
/// What a player has of dungeons (CR 309, 701.49): the dungeon they are in, the dungeons they own
/// outside the game, the ones they have completed and how often they ventured this turn.
/// </summary>
internal sealed class VentureState
{
    private readonly List<string> _completed = [];

    /// <summary>The player's dungeon in the command zone; they have at most one (CR 309.3).</summary>
    public Dungeon? Current { get; internal set; }

    /// <summary>The dungeons the player can bring into the game (CR 309.2). Completing one does not
    /// use it up.</summary>
    public IReadOnlyList<DungeonDefinition> OutsideTheGame { get; private set; } = [];

    /// <summary>The names of the dungeons the player has completed, oldest first (CR 309.7).</summary>
    public IReadOnlyList<string> Completed => _completed;

    public int VenturesThisTurn { get; internal set; }

    /// <summary>Set as the game is built.</summary>
    internal void SetOutsideTheGame(IReadOnlyList<DungeonDefinition> dungeons) => OutsideTheGame = [.. dungeons];

    internal void AddCompleted(string dungeon) => _completed.Add(dungeon);

    /// <summary>For a copy of the game. <see cref="Current"/> still is this game's dungeon until the
    /// copy rebinds it.</summary>
    internal void CopyFrom(VentureState source)
    {
        Current = source.Current;
        OutsideTheGame = [.. source.OutsideTheGame];
        VenturesThisTurn = source.VenturesThisTurn;
        _completed.AddRange(source._completed);
    }
}
