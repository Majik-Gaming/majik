using System.Runtime.CompilerServices;
using Majik.Core.Cards;
using Majik.Core.Players;

namespace Majik.Core.Game;

public sealed partial class TurnState
{
    private const int HistorySeats = 5;
    // The seat order survives a departure and a fork (CR 800.4i). Storing two entry facts is enough:
    // one is needed when the source is excluded, and two distinct objects always satisfy "another" (CR 400.7).
    private record struct SeatHistory(ObjectRef? FirstCreature, bool MoreCreatures, int LifeLost);
    [InlineArray(HistorySeats)]
    private struct SeatHistories
    {
        private SeatHistory _first;
    }

    private SeatHistories _entriesThisTurn;
    private SeatHistories _lastTurn;
    private int _mostSpellsCastLastTurn;

    internal void RecordCreatureEntry(Player controller, ObjectRef creature)
    {
        if (controller.Game is not { } game || SeatOf(game.Players, controller) is not (>= 0 and < HistorySeats and var seat)) return;
        ref var entry = ref _entriesThisTurn[seat];
        if (entry.FirstCreature is null) entry.FirstCreature = creature;
        else if (entry.FirstCreature != creature) entry.MoreCreatures = true;
    }

    // CR 734.1: an entry can only set the first reference or add a second. Two bits per seat
    // undo both changes without copying the inline array into the payment's heap closure.
    private ushort CreatureEntryFlags()
    {
        ushort flags = 0;
        for (var seat = 0; seat < HistorySeats; seat++)
        {
            ref var entry = ref _entriesThisTurn[seat];
            if (entry.FirstCreature is not null) flags |= (ushort)(1 << (seat * 2));
            if (entry.MoreCreatures) flags |= (ushort)(2 << (seat * 2));
        }
        return flags;
    }

    private void RestoreCreatureEntryFlags(ushort flags)
    {
        for (var seat = 0; seat < HistorySeats; seat++)
        {
            ref var entry = ref _entriesThisTurn[seat];
            if ((flags & (1 << (seat * 2))) == 0) entry.FirstCreature = null;
            entry.MoreCreatures = (flags & (2 << (seat * 2))) != 0;
        }
    }

    internal void ClosePreviousTurn(IReadOnlyList<Player> players)
    {
        _lastTurn = _entriesThisTurn;
        _mostSpellsCastLastTurn = 0;
        foreach (var (_, tally) in _spellTallies) _mostSpellsCastLastTurn = Math.Max(_mostSpellsCastLastTurn, tally.All);
        for (var seat = 0; seat < Math.Min(players.Count, HistorySeats); seat++)
            _lastTurn[seat].LifeLost = players[seat].LifeLostThisTurn;
    }

    internal int MostSpellsCastLastTurn => _mostSpellsCastLastTurn;

    internal bool LostLifeLastTurn(Player you, bool opponent)
    {
        if (you.Game is not { } game) return false;
        for (var seat = 0; seat < Math.Min(game.Players.Count, HistorySeats); seat++)
        {
            var whose = game.Players[seat];
            if (_lastTurn[seat].LifeLost > 0 && (opponent ? game.AreOpponents(you.Id, whose.Id) : whose == you))
                return true;
        }
        return false;
    }

    internal bool AnotherCreatureEnteredLastTurn(Player you, ObjectRef? source) =>
        you.Game is { } game && SeatOf(game.Players, you) is >= 0 and < HistorySeats and var seat
        && _lastTurn[seat] is { FirstCreature: { } first, MoreCreatures: var more } && (more || first != source);

    private static int SeatOf(IReadOnlyList<Player> players, Player player)
    {
        for (var i = 0; i < players.Count; i++)
            if (players[i] == player) return i;
        return -1;
    }
}
