using Majik.Core.Dungeons;
using Majik.Core.Players;

namespace Majik.Core.Events;

/// <summary>CR 309.4c, 701.49 — <see cref="Player"/> moved their venture marker into a room.</summary>
internal sealed class VentureMarkerMovedEvent(Player player, Dungeon dungeon, int room) : GameEvent
{
    public Player Player { get; } = player;
    public Dungeon Dungeon { get; } = dungeon;
    public int Room { get; } = room;
}
