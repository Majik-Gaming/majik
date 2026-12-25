using Majik.Core.Players;
using Majik.Core.Simulation;

namespace Majik.Core.Game;

// CR 726, 727 — what the player designations share.
public sealed partial class Game
{
    private Player? _designationTurnSeat;

    // CR 800.4j. Retain the turn's seat even after the player leaves and
    // the turn continues with no active player.
    internal void SetDesignationTurnSeat(Player player) => _designationTurnSeat = player;

    // CR 726.4, 727.4, 800.4a. A fixed order: the monarch, then the initiative.
    private void PassDesignationsOnDeparture()
    {
        _monarch?.PassOnDeparture(_designationTurnSeat);
        _initiative?.PassOnDeparture(_designationTurnSeat);
    }

    internal void RestoreDesignations(Game source, ClonedGame copy)
    {
        RestoreMonarch(source, copy);
        RestoreInitiative(source, copy);
        if (source._designationTurnSeat is { } seat && copy.PlayerMap.TryGetValue(seat, out var copiedSeat))
            SetDesignationTurnSeat(copiedSeat);
    }
}
