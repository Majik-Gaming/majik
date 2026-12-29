using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Players;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;

namespace Majik.Core.Players.Agents;

/// <summary>Adapts a preselected improvise payment to the legacy alternative-cost contract (CR 702.126a).</summary>
public sealed class ImproviseAlternativeCost : IPaysPartOfTotalCost
{
    /// <summary>The underlying additional cost — this is what the cast
    /// flow consumes via its additionalCosts loop.</summary>
    public ImproviseAdditionalCost AdditionalCost { get; }

    /// <summary>Printed mana cost of the spell. Kept for description /
    /// audit; the reduced cost is exposed via
    /// <see cref="AlternativeManaCost"/>.</summary>
    public ManaCost PrintedCost { get; }

    public ManaCost AlternativeManaCost { get; }

    /// <summary>CR 702.126a — each tapped artifact pays for {1} of the total.</summary>
    public ManaCost PayPartOf(ManaCost total) =>
        total.WithGeneric(total.Generic - Math.Min(AdditionalCost.ReductionAmount, total.PlainGeneric));

    public string Description =>
        $"Improvise — tap {AdditionalCost.ReductionAmount} artifact(s), pay {AlternativeManaCost}";

    public ImproviseAlternativeCost(ICard source, ManaCost printedCost, IReadOnlyList<Permanent> chosen)
    {
        if (source == null) throw new ArgumentNullException(nameof(source));
        PrintedCost = printedCost ?? throw new ArgumentNullException(nameof(printedCost));
        if (chosen == null) throw new ArgumentNullException(nameof(chosen));

        AdditionalCost = new ImproviseAdditionalCost(source, chosen);

        // CR 702.127 — only generic pips reduce; colored portion is
        // preserved. Mirrors DelveAlternativeCost.ctor.
        var reduction = Math.Min(AdditionalCost.ReductionAmount, printedCost.PlainGeneric);
        AlternativeManaCost = printedCost.WithGeneric(printedCost.Generic - reduction);
    }

    public bool CanCastFor(ICard card, Player caster)
    {
        if (card == null || caster == null) return false;
        if (card.Zone != ZoneType.Hand) return false;
        if (!ReferenceEquals(card.Owner, caster)) return false;
        return AdditionalCost.CanPay(caster);
    }

    /// <summary>
    /// No-op. The improvise tap-side-effect was already paid as part of
    /// the additional-cost loop in <see cref="Majik.Core.Game.SpellCastFlow"/>.
    /// </summary>
    public void OnResolved(ICard card, Player caster)
    {
        // Intentionally empty — see class xmldoc.
    }
}
