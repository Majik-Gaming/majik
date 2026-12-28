using Majik.Core.Players;

namespace Majik.Core.Effects;

/// <summary>
/// CR 614 / CR 119.7 — "would gain life" intent: every gain (an effect,
/// lifelink, CR 702.15b) is offered to the player's <see cref="ReplacementBus"/>
/// before the total changes. A replacement can scale the gain, turn it into
/// something else, or stop it ("can't gain life", <see cref="CantGainLife"/>).
/// </summary>
public sealed record LifeGainIntent(Player Target, int Amount) : IReplaceableEvent
{
    Player? IReplaceableEvent.AffectedPlayer => Target;

    // A negative amount is the loss that replaces the gain (CR 614.6).
    string IReplaceableEvent.Outcome => Amount switch
    {
        > 0 => $"{Target.Name} gains {Amount} life",
        < 0 => $"{Target.Name} loses {-Amount} life",
        _ => $"{Target.Name} gains no life",
    };

    string IReplaceableEvent.CancelledOutcome => $"{Target.Name} gains no life";

    int IReplaceableEvent.Preference => Amount;
}
