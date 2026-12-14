using Majik.Core.Dungeons;
using Majik.Core.Players;

namespace Majik.Core.Events;

/// <summary>CR 309.7 — <see cref="Player"/> completed a dungeon.</summary>
internal sealed class DungeonCompletedEvent(Player player, Dungeon dungeon) : GameEvent
{
    public Player Player { get; } = player;
    public Dungeon Dungeon { get; } = dungeon;
}
