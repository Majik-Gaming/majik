using Majik.Core.StateMachine;

namespace Majik.Core.Game;

/// <summary>
/// CR 500.8 — insert additional phases directly after the current combat or added main phase.
/// The newest insertion runs first. A combat with a following main has two phase boundaries (CR 505.1b, 506.4).
/// </summary>
public sealed class AdditionalCombatQueue
{
    private enum PendingPhase { Combat, CombatThenMain, Main }
    private readonly List<PendingPhase> _pending = [];

    /// <summary>The number of additional combats still to begin.</summary>
    public int Pending { get; private set; }
    public bool HasAdditional => Pending > 0;
    internal bool IsRunningAddedMain { get; private set; }

    /// <summary>Enqueue an additional combat phase. When
    /// <paramref name="followedByMainPhase"/> is true the extra combat is
    /// followed by an additional (postcombat) main phase (CR 505.1b —
    /// Relentless Assault / World at War). Defaults to combat-only
    /// (CR 506.4 — Combat Celebrant / Fear of Missing Out).</summary>
    public void EnqueueAdditional(bool followedByMainPhase = false)
    {
        _pending.Add(followedByMainPhase ? PendingPhase.CombatThenMain : PendingPhase.Combat);
        Pending++;
    }

    /// <summary>Dequeue the next pending grant (count-only consumer). Combat-only
    /// vs combat-then-main is exposed via the
    /// <see cref="TryConsume(out bool)"/> overload.</summary>
    public bool TryConsume() => TryConsume(out _);

    /// <summary>Consume the next combat and its paired main as a grant. The turn driver starts each phase separately.</summary>
    public bool TryConsume(out bool followedByMainPhase)
    {
        followedByMainPhase = false;
        if (_pending.Count == 0 || _pending[^1] == PendingPhase.Main) return false;
        followedByMainPhase = _pending[^1] == PendingPhase.CombatThenMain;
        _pending.RemoveAt(_pending.Count - 1);
        Pending--;
        return true;
    }

    internal bool TryStartNextPhase(out PhaseStateType phase)
    {
        IsRunningAddedMain = _pending.Count > 0 && _pending[^1] == PendingPhase.Main;
        phase = IsRunningAddedMain ? PhaseStateType.PostCombatMain : PhaseStateType.Combat;
        if (_pending.Count == 0) return false;

        // Leave a paired main pending before running its combat. Any phases created in that combat
        // are then inserted ahead of the paired main, just as after any other phase (CR 500.8).
        if (_pending[^1] == PendingPhase.CombatThenMain) _pending[^1] = PendingPhase.Main;
        else _pending.RemoveAt(_pending.Count - 1);
        if (!IsRunningAddedMain) Pending--;
        return true;
    }

    public void Reset()
    {
        _pending.Clear();
        Pending = 0;
        IsRunningAddedMain = false;
    }

    /// <summary>#5824 — a copy of the game owes the same combat phases (CR 500.8).</summary>
    internal void CarryInto(AdditionalCombatQueue copy)
    {
        copy._pending.AddRange(_pending);
        copy.Pending = Pending;
        copy.IsRunningAddedMain = IsRunningAddedMain;
    }
}
