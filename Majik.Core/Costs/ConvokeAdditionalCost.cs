using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;

namespace Majik.Core.Costs;

/// <summary>
/// CR 702.51 — Convoke. "Your creatures can help cast this spell. Each
/// creature you tap while casting this spell pays for {1} or one mana of
/// that creature's color."
///
/// <para>Convoke is the creature analogue of <see cref="ImproviseAdditionalCost"/>
/// (CR 702.126 — artifacts). It is technically a cost-modifier rather than a
/// true alternative cost: the caster announces the spell at its printed mana
/// cost, then for each untapped creature they control that they choose to tap
/// during cost payment, the cost is reduced by either {1} (one generic pip)
/// OR by one pip matching ANY colour of that creature (CR 702.51b — the
/// per-tap colour-vs-generic choice is the caster's, made independently per
/// tapped creature).</para>
///
/// <para><b>Modeled as an <see cref="IAdditionalCost"/>:</b> the caller (a
/// player agent, a bot probe, or a test) pre-selects untapped creatures the
/// caster controls and hands the resulting <see cref="ConvokeAdditionalCost"/>
/// to <see cref="Majik.Core.Game.SpellCastFlow.CastAsync"/> via the
/// <c>additionalCosts</c> list. The cast flow's CR 601.2f additional-cost
/// loop calls <see cref="CanPay"/> then <see cref="Pay"/>; <see cref="Pay"/>
/// taps the selected creatures, and the cast-flow's mana-cost computation
/// calls <see cref="ApplyTo"/> to reduce both coloured and generic pips
/// before prompting the agent for the remaining mana payment.</para>
///
/// <para>Mirror of <see cref="ImproviseAdditionalCost"/>'s shape. Difference:
/// Improvise reduces only GENERIC pips per CR 702.126; Convoke reduces
/// generic mana or one mana of the creature's colours per CR 702.51a, as
/// <see cref="ConvokeAssignment"/> decides it, which
/// <see cref="ConvokeAlternativeCost.ReduceCost"/> uses too.</para>
///
/// <para>The legacy <see cref="ConvokeAlternativeCost"/> remains as a thin
/// IAlternativeCost discovery shim that wraps an underlying
/// <see cref="ConvokeAdditionalCost"/>, mirroring
/// <see cref="Majik.Core.Players.Agents.ImproviseAlternativeCost"/>. The cast
/// flow consumes Convoke through the additional-cost rail only — the
/// alt-cost shim exists for the bot's probe surface.</para>
///
/// <para>CR rule references: 702.51 (Convoke), 702.126 (Improvise analogue),
/// 605.1 (mana abilities resolve first), 117.7c (cost-reduction floor),
/// 601.2f (additional-cost timing).</para>
/// </summary>
public sealed class ConvokeAdditionalCost : IPaysPartOfTotal
{
    /// <summary>The spell being cast with convoke.</summary>
    public ICard Source { get; }

    /// <summary>
    /// The creatures the caster has selected to tap as Convoke
    /// contributions. Each contributes one pip of cost reduction
    /// (CR 702.51 — {1} generic OR one coloured pip matching the
    /// creature's colour). Order is preserved for diagnostics + future
    /// downstream effects that count "creatures tapped for convoke".
    /// </summary>
    public IReadOnlyList<Permanent> Chosen { get; }

    /// <summary>
    /// Total pip reduction granted by tapping the chosen creatures —
    /// equal to <c>Chosen.Count</c>. Always non-negative.
    /// </summary>
    public int ReductionAmount => Chosen.Count;

    public IReadOnlyList<ICard> PaidWith => Chosen;

    /// <summary>CR 702.51a — each tapped creature pays for {1} or one mana of its colour.</summary>
    public ManaCost PayPartOf(ManaCost total) => ApplyTo(total);

    public string Description =>
        Chosen.Count == 0
            ? "Convoke"
            : $"Convoke — tap {Chosen.Count} creature(s)";

    public ConvokeAdditionalCost(ICard source, IReadOnlyList<Permanent> chosen)
    {
        Source = source ?? throw new ArgumentNullException(nameof(source));
        if (chosen == null) throw new ArgumentNullException(nameof(chosen));
        // Defensive copy — value object semantics; mirrors ImproviseAdditionalCost.
        Chosen = chosen.ToList();
    }

    /// <summary>
    /// CR 702.51a — legality check. Each chosen creature must be on the
    /// battlefield, controlled by the caster, untapped, and of card type
    /// <see cref="CardType.Creature"/>. Duplicates are rejected (tapping
    /// the same permanent twice is nonsense; CR 605.1 / 118.12 — each cost
    /// is paid once).
    /// </summary>
    public bool CanPay(Player caster)
    {
        if (caster == null) return false;

        var seen = new HashSet<Permanent>(ReferenceEqualityComparer.Instance);
        foreach (var c in Chosen)
        {
            if (c == null) return false;
            if (c.Zone != ZoneType.Battlefield) return false;
            if (!ReferenceEquals(c.Controller, caster)) return false;
            if (!c.IsEffectivelyCreature()) return false;
            if (c.IsTapped) return false;
            if (!seen.Add(c)) return false;
        }

        return true;
    }

    /// <summary>
    /// CR 702.51a + CR 605.1 — tap each chosen creature. The cast flow has
    /// already settled mana-ability activations (the agent's
    /// ChooseManaSources prompt fires AFTER the additional-cost loop), so
    /// tapping here happens strictly after any tap-for-mana on the same
    /// creature could have occurred (CR 601.2g cost-payment order).
    ///
    /// Returns false on illegal selection. Already-paid creatures (tapped
    /// mid-flight by an outside effect) are NOT untapped — the cost
    /// short-circuits and reports failure so the cast flow can rewind
    /// per CR 601.2g.
    /// </summary>
    public bool Pay(Player caster)
    {
        if (!CanPay(caster)) return false;

        using (Majik.Core.Primitives.Fx.ChangeTogether(caster))
        {
            foreach (var c in Chosen)
            {
                Majik.Core.Primitives.Fx.Tap(c, caster, asCost: true);
            }
        }

        return true;
    }

    /// <summary>
    /// The mana left once the chosen creatures pay their part (CR 702.51a:
    /// each pays for {1} or for one mana of that creature's colour, a half of
    /// a hybrid symbol or a Phyrexian symbol included). Where the creatures
    /// could leave different mana, this is the first of
    /// <see cref="RestsAfter"/>. A creature that can pay for nothing leaves
    /// the cost as it is.
    ///
    /// <para>X is announced before this runs (CR 601.2b, 601.2f), so the
    /// generic mana here includes it.</para>
    /// </summary>
    public ManaCost ApplyTo(ManaCost printedCost) => RestsAfter(printedCost)[0];

    /// <summary>Every mana the chosen creatures can leave of
    /// <paramref name="total"/> (<see cref="ConvokeAssignment"/>).</summary>
    public IReadOnlyList<ManaCost> RestsAfter(ManaCost total)
    {
        ArgumentNullException.ThrowIfNull(total);
        return ConvokeAssignment.For(total, Chosen).Rests;
    }

    /// <summary>How many of the chosen creatures each pay one mana of
    /// <paramref name="total"/>.</summary>
    public int ManaPaid(ManaCost total)
    {
        ArgumentNullException.ThrowIfNull(total);
        return ConvokeAssignment.For(total, Chosen).Paid;
    }

    /// <summary>
    /// Convenience: enumerate untapped creatures the caster currently
    /// controls. Mirrors the bot's selection-source helper used by
    /// <see cref="Majik.Core.Players.Agents.ConvokeAltCostProbe"/>.
    /// Returned in battlefield-iteration order. Excludes the spell being
    /// cast (per CR 702.51 — "creatures YOU control"; the spell's own
    /// card is in hand or being moved, not yet on the battlefield).
    /// </summary>
    public static IReadOnlyList<Permanent> AvailableCreatures(Player caster)
    {
        if (caster == null) throw new ArgumentNullException(nameof(caster));
        // CR 702.51a + 109.5 — "an untapped creature you control": every
        // battlefield permanent the caster controls that is a creature now
        // (CR 613.1d), so a land animated into a creature can be tapped and a
        // creature card that stopped being a creature cannot.
        return caster.Zones.Battlefield.GetCards()
            .Creatures()
            .Where(c => !c.IsTapped
                        && ReferenceEquals(c.Controller, caster))
            .ToList();
    }
}
