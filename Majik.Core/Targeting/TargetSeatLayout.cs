using System.Collections.Immutable;
using Majik.Core.CardData;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;

namespace Majik.Core.Targeting;

/// <summary>CR 601.2c and 707.10: a printed requirement for each opponent has one announced position per
/// seat. Keep the original seat IDs, including seats whose position was empty, when a spell is copied or forked.</summary>
internal sealed class TargetSeatLayout(ImmutableArray<TargetSeatLayout.Position> positions, int printedCount)
{
    internal readonly record struct Position(int Slot, Guid? Seat);

    // The ordinary target path needs only an empty reference. Each expansion creates its own bindings.
    internal sealed record Binding(bool EachOpponent, Guid? Seat, int? PrintedSlot)
    {
        internal static Binding Declared { get; } = new(true, null, null);
    }

    internal static TargetSeatLayout? Bind(IReadOnlyList<TargetRequest?> requests, GameContext game, Player caster)
    {
        var first = 0;
        while (first < requests.Count && requests[first]?.EachOpponent != true) first++;
        if (first == requests.Count) return null;

        var layout = ImmutableArray.CreateBuilder<Position>();
        var opponents = game.AllPlayers.Where(player => player.IsInGame && ContextOpponents.AreOpposed(caster, player)).ToArray();
        for (var slot = 0; slot < requests.Count; slot++)
        {
            if (requests[slot]?.EachOpponent == true)
            {
                foreach (var opponent in opponents)
                    layout.Add(new(slot, opponent.Id));
            }
            else
                layout.Add(new(slot, null));
        }
        return new(layout.ToImmutable(), requests.Count);
    }

    internal int PositionOf(int printedSlot)
    {
        for (var i = 0; i < positions.Length; i++)
            if (positions[i].Slot == printedSlot) return i;
        return -1;
    }

    internal TargetRequest?[] Expand(IReadOnlyList<TargetRequest?> requests)
    {
        var expanded = new TargetRequest?[positions.Length];
        for (var i = 0; i < positions.Length; i++)
        {
            var (slot, seat) = positions[i];
            if (requests[slot] is not { } request) continue;
            expanded[i] = request with
            {
                SeatBinding = new Binding(request.EachOpponent, seat, slot),
                DistinctFromRequest = request.DistinctFromRequest is { } distinct ? PositionOf(distinct) : null,
                ControlledByRequest = request.ControlledByRequest is { } controller ? PositionOf(controller) : null,
            };
        }
        return expanded;
    }

    internal TargetSeatLayout CopyForFork() =>
        new(ImmutableArray.Create(positions.AsSpan()), printedCount);

    // CR 608.2b, 701.8a: after the seat-by-seat legality check, the printed instruction sees a
    // single group of picks. Non-partitioned instructions keep their original slot indexes.
    internal IReadOnlyList<IReadOnlyList<object>> Combine(IReadOnlyList<IReadOnlyList<object>> chosen)
    {
        var printed = new IReadOnlyList<object>[printedCount];
        Array.Fill(printed, Array.Empty<object>());
        for (var i = 0; i < positions.Length; i++)
        {
            var (slot, seat) = positions[i];
            if (seat is null)
                printed[slot] = chosen[i];
            else if (chosen[i].Count > 0)
            {
                if (printed[slot] is not List<object> targets)
                    printed[slot] = targets = [];
                targets.AddRange(chosen[i]);
            }
        }
        return printed;
    }
}
