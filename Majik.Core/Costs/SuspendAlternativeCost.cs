using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;

namespace Majik.Core.Costs;

/// <summary>CR 116.2f, 702.62a: the printed cost and time counters of the suspend special action.</summary>
public sealed class SuspendAlternativeCost : IAlternativeCost
{
    /// <summary>Number of time counters stamped on the card when suspended
    /// (the "N" in "Suspend N—[cost]").</summary>
    public int TimeCounters { get; }

    public string Description => $"Suspend {TimeCounters}—{AlternativeManaCost}";

    /// <summary>The mana cost paid to suspend the card. CR 702.62b — this
    /// replaces the printed mana cost when suspending.</summary>
    public ManaCost AlternativeManaCost { get; }

    public SuspendAlternativeCost(int timeCounters, ManaCost suspendCost)
    {
        if (timeCounters < 0)
            throw new ArgumentOutOfRangeException(nameof(timeCounters),
                "Suspend N requires N ≥ 0 (CR 702.62a).");
        TimeCounters = timeCounters;
        AlternativeManaCost = suspendCost ?? throw new ArgumentNullException(nameof(suspendCost));
    }

    /// <summary>
    /// CR 702.62b — Suspend may only be performed on a card in the player's
    /// hand. Owner-gate matches the alt-cost contract (only the card's
    /// owner may suspend it; CR 702.62b "rather than cast a card from your
    /// hand").
    /// </summary>
    public bool CanCastFor(ICard card, Player caster) =>
        card.Zone == ZoneType.Hand && ReferenceEquals(card.Owner, caster);

    /// <summary>The suspend special action never enters the spell-resolution pipeline.</summary>
    public void OnResolved(ICard card, Player caster) { }
}
