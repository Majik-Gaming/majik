using Majik.Core.Players;

namespace Majik.Core.Events;

/// <summary>CR 727.4, 727.5. <see cref="Taker"/> takes the initiative. On a retake
/// <see cref="Previous"/> is <see cref="Taker"/>.</summary>
internal sealed class InitiativeTakenEvent(Player? previous, Player taker) : GameEvent
{
    public Player? Previous { get; } = previous;
    public Player Taker { get; } = taker;
}
