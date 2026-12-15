using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Payments;
using Majik.Core.Players;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;

namespace Majik.Core.Costs;

/// <summary>
/// CR 702.51a-b — a way to pay the locked total. Each untapped creature
/// the caster controls can pay one generic mana or one mana of a colour it
/// currently has. The spell may be cast for any permitted price.
///
/// <para><see cref="IPaysPartOfTotal"/> uses the additional-cost interface
/// for payment and reversal. Convoke adds nothing to the total and leaves
/// its mana value alone. <see cref="TotalCostPayments"/> asks for creatures
/// before the mana prompt, reserves them during mana activation and leaves
/// <see cref="Pay"/> to tap them at CR 601.2h.</para>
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
    /// Mana paid by tapping the chosen creatures —
    /// equal to <c>Chosen.Count</c>. Always non-negative.
    /// </summary>
    public int ReductionAmount => Chosen.Count;

    // CR 400.7 — a mana ability activated after the choice (CR 601.2g) can make
    // a chosen permanent leave and return as an object nobody chose.
    private readonly ObjectPayment.Nomination _chosenObjects;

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
        _chosenObjects = new(Chosen);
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
        if (caster == null || !_chosenObjects.IsCurrent) return false;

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
    /// CR 601.2h — check the selected creatures after mana abilities
    /// have resolved, then tap them together.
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
