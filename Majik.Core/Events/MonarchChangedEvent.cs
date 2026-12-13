using Majik.Core.Players;

namespace Majik.Core.Events;

/// <summary>CR 724.3, 724.4. The committing game's previous and new monarch.</summary>
internal sealed class MonarchChangedEvent(Player? previousMonarch, Player? newMonarch) : GameEvent
{
    public Player? PreviousMonarch { get; } = previousMonarch;
    public Player? NewMonarch { get; } = newMonarch;
}
