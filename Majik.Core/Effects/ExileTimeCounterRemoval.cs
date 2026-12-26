using Majik.Core.Cards;
using Majik.Core.Players;

namespace Majik.Core.Effects;

/// <summary>A would-remove event for the time counters on one exile object (CR 614, 616).</summary>
public sealed record ExileTimeCounterRemoval(Card Card, ObjectRef Object, int Amount) : IReplaceableEvent
{
    Player? IReplaceableEvent.AffectedPlayer => Card.Owner;
    string IReplaceableEvent.Outcome => $"Remove {Amount} time counter(s) from {Card.Name}";
    string IReplaceableEvent.CancelledOutcome => $"Leave the time counters on {Card.Name}";
    int IReplaceableEvent.Preference => 0;
}
