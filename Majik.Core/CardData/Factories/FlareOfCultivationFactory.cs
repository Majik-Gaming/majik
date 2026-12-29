using Majik.Core.CardData.Definitions;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Named-card factory for Flare of Cultivation (Modern Horizons 3, {1}{G}{G}).
///
/// Sorcery. Oracle text:
///   "You may sacrifice a nontoken green creature rather than pay this spell's
///    mana cost.
///    Search your library for up to two basic land cards, reveal those cards,
///    put one onto the battlefield tapped and the other into your hand, then
///    shuffle."
///
/// ## Implemented (v1)
///
/// - Sorcery shape, mana cost {1}{G}{G}, green identity (MV 3).
/// - NamedCardFactory dispatch via <c>[CardName]</c> source-generator.
/// - Resolve effect: the shared split basic-land search (CR 701.23, 701.24).
/// - Alternative cost (<see cref="SacrificeNontokenGreenCreatureAlternativeCost"/>):
///   the caster may sacrifice a nontoken green creature they control on the
///   battlefield instead of paying {1}{G}{G}. Recolored sibling of Flare of
///   Denial's blue alt cost. No printed timing restriction (CR 118.9).
///
/// Bot probe: <see cref="FlareOfCultivationAltCostProbe"/> surfaces sacrifice
/// candidates for the heuristic bot agent; to be wired into
/// <see cref="Majik.Core.Players.Agents.AlternativeCostProbeRegistry.CreateDefault"/>
/// alongside the rest of the Flare cycle when the alt-cost probes are
/// registered (the cycle's probes are not yet registered there — same posture
/// as <see cref="FlareOfDenialAltCostProbe"/>).
///
/// CR citations:
///   CR 118.9   — alternative cost
///   CR 701.18  — sacrifice
///   CR 701.19a — search a library
///   CR 701.20a — post-search shuffle
///
/// </summary>
[CardName("Flare of Cultivation")]
public static class FlareOfCultivationFactory
{
    public const string CardName = "Flare of Cultivation";
    public const string PrintedManaCost = "{1}{G}{G}";

    /// <summary>CardDef DSL — card shape only. Resolve-time tutor body is
    /// built via <see cref="BuildSpellDefinition"/>.</summary>
    public static CardDef Define() => CardDef.Sorcery(CardName, PrintedManaCost);

    public static Sorcery Create(Player owner) =>
        (Sorcery)CardDefRuntime.Build(Define(), owner);

    /// <summary>Builds the same search when either cast price was paid (CR 608.2c).</summary>
    public static SpellDefinition BuildSpellDefinition(Player caster)
    {
        ArgumentNullException.ThrowIfNull(caster);
        var search = new EffectDef.SearchForLands(LandQuality.Of(basic: true, []), FoundLandsGo.TappedBattlefieldThenHand)
        {
            Count = 2,
            UpTo = true,
            SaysCard = true,
        };
        return new SpellDef(default, search).ToSpellDefinition(null, CardName, PrintedManaCost, caster);
    }
}

/// <summary>
/// Bot probe: surfaces <see cref="SacrificeNontokenGreenCreatureAlternativeCost"/>
/// candidates for Flare of Cultivation during the heuristic bot's spell-cast
/// enumeration.
///
/// For each nontoken green creature the caster controls on the battlefield,
/// yields one <see cref="SacrificeNontokenGreenCreatureAlternativeCost"/>
/// instance (one per eligible sacrifice candidate). Recolored sibling of
/// <see cref="FlareOfDenialAltCostProbe"/>. No timing restriction is emitted.
/// </summary>
public sealed class FlareOfCultivationAltCostProbe : Majik.Core.Players.Agents.IAlternativeCostProbe
{
    public IEnumerable<IAlternativeCost> CandidatesFor(ICard card, Player caster, GameContext ctx)
    {
        if (card.Name != FlareOfCultivationFactory.CardName) yield break;
        if (card.Zone != ZoneType.Hand) yield break;
        if (!ReferenceEquals(card.Owner, caster)) yield break;

        foreach (var battlefield in caster.Zones.Battlefield.GetCards())
        {
            if (battlefield is not Permanent perm) continue;
            if (!CurrentCharacteristics.HasType(perm, CardType.Creature)) continue;
            if (perm.IsToken) continue;
            if (!CardColors.GetColors(perm).Contains(ManaColor.Green)) continue;
            yield return new SacrificeNontokenGreenCreatureAlternativeCost(perm);
        }
    }
}
