using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;

namespace Majik.Core.Costs;

/// <summary>
/// CR 702.51 — compatibility adapter for the legacy bot probe and
/// factory callers. The one-argument form exposes the printed cost.
/// Given creatures, it reports the first remainder computed by the
/// same assignment as <see cref="ConvokeAdditionalCost"/>. Actual casts
/// use <see cref="TotalCostPayments"/> after the total is locked.
/// </summary>
public sealed class ConvokeAlternativeCost : IPaysPartOfTotalCost
{
    /// <summary>
    /// The preselected payment, or null for the marker-only constructor.
    /// </summary>
    public ConvokeAdditionalCost? AdditionalCost { get; }

    /// <summary>The spell's printed mana cost.</summary>
    public ManaCost PrintedCost { get; }

    /// <summary>The mana cost the agent will be prompted for. With a real
    /// <see cref="AdditionalCost"/> selection this is the printed cost
    /// post-convoke reduction; on the legacy shim this is the printed
    /// cost unchanged.</summary>
    public ManaCost AlternativeManaCost { get; }

    /// <summary>CR 702.51a — each tapped creature pays for {1} or one mana of its colour of the total.</summary>
    public ManaCost PayPartOf(ManaCost total) => AdditionalCost?.ApplyTo(total) ?? total;

    public string Description =>
        AdditionalCost == null
            ? "Convoke"
            : $"Convoke — tap {AdditionalCost.ReductionAmount} creature(s), pay {AlternativeManaCost}";

    /// <summary>
    /// Legacy marker-only constructor — kept for back-compat with the
    /// shape-only / template-builder path
    /// (<see cref="Majik.Core.CardData.Factories.ChordOfCallingFactory.BuildAlternativeCost"/>).
    /// Returns the printed cost unchanged; callers wanting actual
    /// per-creature reduction should use the three-arg constructor or
    /// route a <see cref="ConvokeAdditionalCost"/> through SpellCastFlow's
    /// additional-cost rail directly.
    /// </summary>
    public ConvokeAlternativeCost(ManaCost printedCost)
    {
        PrintedCost = printedCost ?? throw new ArgumentNullException(nameof(printedCost));
        AlternativeManaCost = printedCost;
        AdditionalCost = null;
    }

    /// <summary>
    /// Project a creature selection onto the legacy probe's price.
    /// </summary>
    public ConvokeAlternativeCost(ICard source, ManaCost printedCost, IReadOnlyList<Permanent> chosen)
    {
        if (source == null) throw new ArgumentNullException(nameof(source));
        PrintedCost = printedCost ?? throw new ArgumentNullException(nameof(printedCost));
        if (chosen == null) throw new ArgumentNullException(nameof(chosen));

        AdditionalCost = new ConvokeAdditionalCost(source, chosen);

        AlternativeManaCost = AdditionalCost.ApplyTo(printedCost);
    }

    /// <summary>
    /// The mana left of <paramref name="printedCost"/> once
    /// <paramref name="tappedCreatures"/> pay their part, by the one convoke
    /// assignment (<see cref="ConvokeAssignment"/>, CR 702.51a): the first of
    /// the ways they could. Not called from the cast flow.
    /// </summary>
    public static ManaCost ReduceCost(ManaCost printedCost, IReadOnlyList<Permanent>? tappedCreatures)
    {
        if (printedCost == null) throw new ArgumentNullException(nameof(printedCost));
        return tappedCreatures == null
            ? printedCost
            : ConvokeAssignment.For(printedCost, tappedCreatures).Rests[0];
    }

    public bool CanCastFor(ICard card, Player caster) =>
        card != null
        && card.Zone == ZoneType.Hand
        && ReferenceEquals(card.Owner, caster);

    public void OnResolved(ICard card, Player caster)
    {
        // No post-resolution side-effect. Convoke only affects cost
        // payment; resolution proceeds normally (CR 702.51c).
    }
}
