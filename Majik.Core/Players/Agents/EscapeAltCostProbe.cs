using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;

namespace Majik.Core.Players.Agents;

/// <summary>
/// CR 702.138 — Escape alternative-cost probe. Surfaces
/// <see cref="EscapeAlternativeCost"/> candidates for the bot's spell-cast
/// enumeration.
///
/// An Escape-bearing card is identified by the lookup delegate
/// (data-driven, same shape as <see cref="DiscardedThisTurnAltCostProbe"/> /
/// <see cref="EnergyAltCostProbe"/>) — callers wire the named-card
/// factories' descriptors, or eventually an oracle-text parser. For
/// each graveyard-resident card the lookup returns a descriptor for,
/// the probe yields one <see cref="EscapeAlternativeCost"/> candidate
/// IFF the caster has enough OTHER cards in graveyard to satisfy the
/// exile rider.
///
/// Probe-level filtering:
///   * Card must be in the caster's graveyard (CR 702.138a — Escape
///     functions only while the card is in a graveyard).
///   * Caster must own the card ("your graveyard").
///   * Caster's graveyard must contain at least
///     <see cref="EscapeDescriptor.ExileCount"/> OTHER cards (pre-filter
///     mirrors <see cref="EscapeAlternativeCost.IsLegalInContext"/>;
///     saves the bot from enumerating unpayable candidates).
///
/// The bot still calls <see cref="IAlternativeCost.CanCastFor(ICard, Player)"/>
/// before bidding, so this probe is the pre-filter, not the source of
/// truth. Composable with the other probes via the bot's
/// <see cref="AlternativeCostProbeRegistry"/>.
/// </summary>
public sealed class EscapeAltCostProbe : IAlternativeCostProbe
{
    /// <summary>Descriptor of a printed Escape cost on a card. <see cref="ExileCount"/>
    /// is the number of OTHER graveyard cards the Escape rider exiles.</summary>
    public readonly record struct EscapeDescriptor(ManaCost EscapeManaCost, int ExileCount);

    private readonly Func<ICard, EscapeDescriptor?> _lookup;

    public EscapeAltCostProbe(Func<ICard, EscapeDescriptor?> lookup)
    {
        _lookup = lookup ?? throw new ArgumentNullException(nameof(lookup));
    }

    public IEnumerable<IAlternativeCost> CandidatesFor(ICard card, Player caster, GameContext ctx)
    {
        if (card.Zone != ZoneType.Graveyard) yield break;
        if (!ReferenceEquals(card.Owner, caster)) yield break;

        // A granted escape is the offer's own list: each spell of the card.
        if (card is Card { RuntimeEscapeExileCount: not null } granted)
        {
            foreach (var cost in GrantedCandidates.Of(granted, caster, ctx, Game.Offering.CastOptions.EscapeKind))
                yield return cost;
            yield break;
        }

        var desc = _lookup(card);
        if (desc is not { } d) yield break;
        if (d.ExileCount <= 0) yield break;

        // Pre-filter: caster must have ExileCount OTHER cards in
        // graveyard (matches EscapeAlternativeCost.IsLegalInContext).
        var others = caster.Zones.Graveyard.GetCards()
            .Count(c => !ReferenceEquals(c, card));
        if (others < d.ExileCount) yield break;

        // CR 118.6 — the judge the cast asks: nothing to propose if it can't be paid.
        var way = new EscapeAlternativeCost(d.EscapeManaCost, d.ExileCount);
        if (UnpayableCost.Applies(card, way)) yield break;
        yield return way;
    }

    /// <summary>
    /// The escape cost the card carries: a runtime grant first (Underworld Breach's "Each nonland card in your graveyard
    /// has escape ...", <see cref="Majik.Core.Cards.Card.GrantRuntimeEscape"/>), else the printed cost recorded on the
    /// card as it was built (CR 702.138a). No list of card names: a card's price is what its own build recorded.
    /// </summary>
    public static EscapeDescriptor? DefaultLookup(ICard card)
    {
        if (card is not Card concrete) return null;
        if (concrete.RuntimeEscapeCost is { } cost && concrete.RuntimeEscapeExileCount is { } count)
            return new EscapeDescriptor(cost, count);
        return concrete.PrintedEscape is { } printed ? new EscapeDescriptor(printed.ManaCost, printed.ExileCount) : null;
    }
}
