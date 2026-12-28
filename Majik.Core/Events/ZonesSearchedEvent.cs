using Majik.Core.Players;
using Majik.Core.Zones;

namespace Majik.Core.Events;

/// <summary>CR 701.23a, 701.23f. Which zones a player searched, where the instruction let them choose. Everybody may
/// know that; what was looked for in vain is not said. A limited library search still counts as a search. A search that
/// can only be of the library doesn't publish this yet.</summary>
public sealed class ZonesSearchedEvent(Player player, SearchZones zones) : GameEvent
{
    public Player Player { get; } = player;
    public SearchZones Zones { get; } = zones;
}
