using Majik.Core.Abilities;
using Majik.Core.CardData.Definitions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Services;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Named-card factory for Bontu's Last Reckoning (Hour of Devastation,
/// {1}{B}{B}).
///
/// Sorcery. Oracle text (verified against Scryfall):
///   "Destroy all creatures. Lands you control don't untap during your
///    next untap step."
///
/// ## Implemented (v1)
/// - <b>Card shape</b>: Sorcery, black, {1}{B}{B}. Materialised from the
///   embedded JSON definition (<c>bontus-last-reckoning.json</c>) via
///   <see cref="CardDefinitionLoader.FromEmbeddedResource"/> +
///   <see cref="CardDefinitionFactory.Build"/> — same shape-from-JSON
///   posture as <see cref="BoomBustFactory"/>.
/// - <b>Resolve</b> (via <see cref="BuildResolveEffect"/>) — two ordered
///   clauses (CR 608.2c — resolve text top to bottom):
///     1. <b>Destroy all creatures.</b> Every <see cref="Creature"/> on every
///        supplied player's battlefield is routed to its owner's graveyard
///        via <see cref="OracleSpellBinder.MoveToGraveyard"/> with a plain
///        <see cref="Majik.Core.Zones.ZoneMoveReason.Destroy"/> (CR 701.7).
///        Unlike <see cref="WrathOfGodFactory"/>, Bontu's has NO "can't be
///        regenerated" rider, so regeneration shields (CR 701.15) and
///        indestructible (CR 702.12) both apply. Symmetric sweep — no
///        controller restriction (CR 700.3). Battlefields are snapshotted
///        up front because <c>MoveToGraveyard</c> mutates the zone in place.
///     2. <b>Lands you control don't untap during your next untap step.</b>
///        Each <see cref="Land"/> the caster controls at resolution doesn't
///        untap during the caster's next untap step
///        (<see cref="UntapStepRestrictions.SkipNextUntapStepOf"/>, CR 502.3,
///        611.2b), which the untap step itself ends.
///
/// ## Notes
/// - The lands are read at resolution. Those that arrive later should be held
///   too (CR 611.2c): Majik-Gaming/majik#5863.
/// </summary>
[CardName("Bontu's Last Reckoning")]
public static class BontusLastReckoningFactory
{
    public const string CardName = "Bontu's Last Reckoning";
    public const string Slug = "bontus-last-reckoning";
    public const string PrintedManaCost = "{1}{B}{B}";

    /// <summary>
    /// Build the Bontu's Last Reckoning sorcery shape (Sorcery, black,
    /// {1}{B}{B}) from the embedded JSON definition. This is the overload
    /// <see cref="NamedCardFactory"/> dispatches to; the resolve body is
    /// built on demand via <see cref="BuildResolveEffect"/>.
    /// </summary>
    public static Sorcery Create(Player owner)
    {
        ArgumentNullException.ThrowIfNull(owner);
        var def = CardDefinitionLoader.FromEmbeddedResource(Slug);
        return (Sorcery)CardDefinitionFactory.Build(def, owner);
    }

    /// <summary>
    /// Build Bontu's Last Reckoning's resolve effect:
    ///   1. Destroy all creatures (plain destroy — regen/indestructible apply).
    ///   2. Lands <paramref name="caster"/> controls don't untap during the
    ///      caster's next untap step (CR 502.3).
    /// </summary>
    /// <param name="caster">The player who cast the spell. Used to scope the
    /// untap-skip to "lands you control" and to match the one-shot cleanup to
    /// "your next untap step".</param>
    /// <param name="allPlayers">All players whose battlefields are swept for
    /// the "destroy all creatures" clause — typically <c>Game.Players</c>.</param>
    public static IReadOnlyList<IEffect> BuildResolveEffect(
        Player caster,
        IReadOnlyList<Player> allPlayers)
    {
        ArgumentNullException.ThrowIfNull(caster);
        ArgumentNullException.ThrowIfNull(allPlayers);

        return new IEffect[]
        {
            new Effect(
                $"{CardName}: destroy all creatures; lands you control skip your next untap step.",
                async rc =>
                {
                    await DestroyAllCreaturesAsync(allPlayers, rc).ConfigureAwait(false);
                    SkipLandsNextUntap(caster);
                }),
        };
    }

    // -----------------------------------------------------------------------
    // Clause 1 — Destroy all creatures (CR 701.7, plain destroy)
    // -----------------------------------------------------------------------

    private static async ValueTask DestroyAllCreaturesAsync(IReadOnlyList<Player> allPlayers, ResolutionContext rc)
    {
        // Snapshot every battlefield up front — MoveToGraveyard mutates the
        // source zone in place.
        var leaving = new List<ICard>();
        foreach (var pl in ApnapOrdering.PlayersThisTurn(allPlayers))
        {
            if (pl == null) continue;
            var creatures = pl.Zones.Battlefield.GetCards()
                .Creatures()
                .ToList();
            foreach (var c in creatures)
            {
                // CR 701.7 — plain Destroy. No "can't be regenerated" rider on
                // Bontu's, so regeneration (CR 701.15) and indestructible
                // (CR 702.12) both apply.
                leaving.Add(c);
            }
        }
        await OracleSpellBinder.MoveToGraveyardAsync(leaving, Majik.Core.Zones.ZoneMoveReason.Destroy, rc).ConfigureAwait(false);
    }

    // -----------------------------------------------------------------------
    // Clause 2 — "Lands you control don't untap during your next untap step"
    // (CR 502.3). The lands are read at resolution; those that join later are
    // Majik-Gaming/majik#5863.
    // -----------------------------------------------------------------------

    private static void SkipLandsNextUntap(Player caster)
    {
        var lands = caster.Zones.Battlefield
            .GetCards()
            .OfType<Permanent>()
            .Where(p => p.HasType(CardType.Land))
            .ToList();

        foreach (var land in lands) UntapStepRestrictions.SkipNextUntapStepOf(land, caster);
    }
}
