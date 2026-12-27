using Majik.Core.StateMachine;

namespace Majik.Core.Game;

/// <summary>CR 500.8 — insert phases immediately after their anchor, newest grant first.</summary>
public sealed class AdditionalCombatQueue
{
    private enum PendingPhase { Combat, CombatThenMain, Main }
    private readonly record struct Insertion(PendingPhase Kind, long GrantId);

    private readonly List<Insertion> _pending = [];
    private List<Insertion>? _afterOrdinaryCombat;
    private List<Insertion>? _afterSecondMain;
    private PhaseStateType? _phase;
    private int _mainOrdinal;
    private long _lastGrantId;

    /// <summary>The number of additional combats still to begin, including those booked for later.</summary>
    public int Pending { get; private set; }
    public bool HasAdditional => Pending > 0;

    internal PhaseStateType? AddedPhase { get; private set; }
    internal PhaseStateType OrdinarySuccessor { get; private set; }

    /// <summary>The grant whose added combat is in progress, for effects bound to that combat.</summary>
    internal long? ActiveCombatGrantId { get; private set; }

    private bool InMain => _phase is PhaseStateType.PreCombatMain or PhaseStateType.PostCombatMain;

    // CR 505.1b. A coarse postcombat step supplied without driving the turn stands for the ordinary second main.
    internal bool IsSecondMain => _mainOrdinal == 0 || InMain && _mainOrdinal == 2;

    private bool CombatStillAhead => HasAdditional
        || AddedPhase is not null && OrdinarySuccessor == PhaseStateType.Combat;

    /// <summary>Whether attackers can still be declared this turn (CR 500.8, 508.1), asked in <paramref name="step"/>.</summary>
    internal static bool CombatAhead(Game? game, StepStateType? step) =>
        step is >= StepStateType.Untap and <= StepStateType.BeginningOfCombat
        || step is > StepStateType.BeginningOfCombat and < StepStateType.End
            && game?.Services.Registries.AdditionalCombats.CombatStillAhead == true;

    /// <summary>Insert an additional combat after the running phase (CR 500.8, 506.4).
    /// A combat queued before driving the turn follows its ordinary combat.</summary>
    public void EnqueueAdditional(bool followedByMainPhase = false)
    {
        if (_phase == PhaseStateType.TurnEnding) return;
        var destination = InMain || _phase == PhaseStateType.Combat
            ? _pending
            : _afterOrdinaryCombat ??= [];
        Enqueue(destination, followedByMainPhase);
    }

    /// <summary>Insert combat and its following main after this main, if one is in progress (CR 500.8).</summary>
    internal long? EnqueueAfterThisMain() => InMain ? Enqueue(_pending, followedByMainPhase: true) : null;

    internal bool CanEnqueueAfterSecondMain => _phase != PhaseStateType.TurnEnding
        && (_mainOrdinal < 2 || _mainOrdinal == 2 && InMain);

    /// <summary>Insert combat and its following main after the second main this turn (CR 505.1b).
    /// Return the grant's identity, or null once the anchor has passed.</summary>
    internal long? EnqueueAfterSecondMain()
    {
        if (!CanEnqueueAfterSecondMain) return null;
        if (_mainOrdinal == 2) return EnqueueAfterThisMain();
        return Enqueue(_afterSecondMain ??= [], followedByMainPhase: true);
    }

    private long Enqueue(List<Insertion> destination, bool followedByMainPhase)
    {
        var id = ++_lastGrantId;
        destination.Add(new(followedByMainPhase ? PendingPhase.CombatThenMain : PendingPhase.Combat, id));
        Pending++;
        return id;
    }

    internal void EnterMain(PhaseStateType phase)
    {
        // A fork already inside this main keeps its count. Coarse resumes into a
        // postcombat main have at least one earlier main (CR 505.1a–b).
        if (_phase == phase) return;
        _phase = phase;
        _mainOrdinal = phase == PhaseStateType.PreCombatMain ? 1 : Math.Max(2, _mainOrdinal + 1);
        if (_mainOrdinal == 2) Activate(_afterSecondMain);
    }

    internal void EnterCombat()
    {
        _phase = PhaseStateType.Combat;
        _mainOrdinal = Math.Max(1, _mainOrdinal);
        if (AddedPhase is null) Activate(_afterOrdinaryCombat);
    }

    private void Activate(List<Insertion>? waiting)
    {
        if (waiting is not { Count: > 0 }) return;
        _pending.AddRange(waiting);
        waiting.Clear();
    }

    internal void LeavePhase() => _phase = null;

    internal void EnterEnding()
    {
        Reset();
        _phase = PhaseStateType.TurnEnding;
    }

    /// <summary>Dequeue the next pending combat grant (count-only consumer).</summary>
    public bool TryConsume() => TryConsume(out _);

    /// <summary>Consume the next combat and its paired main as a grant. The turn driver starts each phase separately.</summary>
    public bool TryConsume(out bool followedByMainPhase)
    {
        var queue = _pending.Count == 0 ? _afterOrdinaryCombat : _pending;
        followedByMainPhase = false;
        if (queue is not { Count: > 0 } || queue[^1].Kind == PendingPhase.Main) return false;
        followedByMainPhase = queue[^1].Kind == PendingPhase.CombatThenMain;
        queue.RemoveAt(queue.Count - 1);
        Pending--;
        return true;
    }

    internal bool TryStartNextPhase(PhaseStateType ordinarySuccessor, out PhaseStateType phase)
    {
        AddedPhase = null;
        ActiveCombatGrantId = null;
        phase = default;
        if (_pending.Count == 0) return false;

        var insertion = _pending[^1];
        phase = insertion.Kind == PendingPhase.Main ? PhaseStateType.PostCombatMain : PhaseStateType.Combat;
        AddedPhase = phase;
        OrdinarySuccessor = ordinarySuccessor;
        // Keep the pair together while letting insertions in either phase go first (CR 500.8).
        if (insertion.Kind == PendingPhase.CombatThenMain) _pending[^1] = insertion with { Kind = PendingPhase.Main };
        else _pending.RemoveAt(_pending.Count - 1);
        if (phase == PhaseStateType.Combat)
        {
            ActiveCombatGrantId = insertion.GrantId;
            Pending--;
        }
        return true;
    }

    public void Reset()
    {
        _pending.Clear();
        _afterOrdinaryCombat?.Clear();
        _afterSecondMain?.Clear();
        _phase = null;
        _mainOrdinal = 0;
        Pending = 0;
        AddedPhase = null;
        ActiveCombatGrantId = null;
        OrdinarySuccessor = default;
    }

    /// <summary>#5824 — a copy keeps the pending phases and the current phase's continuation.</summary>
    internal void CarryInto(AdditionalCombatQueue copy)
    {
        copy._pending.AddRange(_pending);
        if (_afterOrdinaryCombat is { Count: > 0 }) copy._afterOrdinaryCombat = [.. _afterOrdinaryCombat];
        if (_afterSecondMain is { Count: > 0 }) copy._afterSecondMain = [.. _afterSecondMain];
        copy._phase = _phase;
        copy._mainOrdinal = _mainOrdinal;
        copy._lastGrantId = _lastGrantId;
        copy.Pending = Pending;
        copy.AddedPhase = AddedPhase;
        copy.ActiveCombatGrantId = ActiveCombatGrantId;
        copy.OrdinarySuccessor = OrdinarySuccessor;
    }
}
