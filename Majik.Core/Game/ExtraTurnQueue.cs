using Majik.Core.Players;

namespace Majik.Core.Game;

/// <summary>
/// CR 500.7 — extra-turn ordering. Effects that grant a player an
/// extra turn (Time Walk, Beacon of Tomorrows, Temporal Manipulation,
/// etc.) push onto this queue. The next turn the engine asks for is
/// pulled from here first; only when empty does normal round-robin
/// passing proceed.
///
/// CR 500.7 — if multiple extra turns are queued by overlapping effects,
/// the last-added turn is taken next (LIFO). Modelled as a stack.
/// </summary>
public sealed class ExtraTurnQueue
{
    private readonly Stack<Player> _pending = new();

    private Dictionary<Guid, int>? _skippedTurns;

    public int Pending => _pending.Count;

    /// <summary>CR 614.10a. Replace the next scheduled turn of this player before it starts.</summary>
    internal void SkipNextTurn(Player player, int count = 1)
    {
        var skipped = _skippedTurns ??= [];
        skipped[player.Id] = checked(skipped.GetValueOrDefault(player.Id) + count);
    }

    internal int SkipsScheduledFor(Player player) => _skippedTurns?.GetValueOrDefault(player.Id) ?? 0;

    internal bool ConsumeSkip(Player player)
    {
        if (_skippedTurns is not { } skipped || !skipped.TryGetValue(player.Id, out var count)) return false;
        if (count == 1) skipped.Remove(player.Id);
        else skipped[player.Id] = count - 1;
        return true;
    }

    internal void CarryInto(ExtraTurnQueue copy, IReadOnlyDictionary<Player, Player> players)
    {
        if (_skippedTurns is { Count: > 0 } skipped) copy._skippedTurns = new(skipped);
        if (_pending.Count == 0) return;
        var latestFirst = _pending.ToArray();
        for (var i = latestFirst.Length - 1; i >= 0; i--)
            if (players.TryGetValue(latestFirst[i], out var player))
                copy._pending.Push(player);
    }

    public void EnqueueExtraTurn(Player player)
    {
        if (player == null) throw new ArgumentNullException(nameof(player));
        _pending.Push(player);
    }

    public bool TryDequeueNext(out Player? next)
    {
        if (_pending.Count == 0) { next = null; return false; }
        next = _pending.Pop();
        return true;
    }
}
