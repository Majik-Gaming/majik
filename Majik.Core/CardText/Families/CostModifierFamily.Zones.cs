using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

public sealed partial class CostModifierFamily
{
    private const string HumanAndNonHuman = "This spell costs {2} less to cast if you control a Human creature and a non-Human creature.";
    private const string Otter = "This spell costs {1} less to cast if you control an Otter.";

    private static readonly CostSpellFilter Creature = new CostSpellFilter.Type(CardType.Creature);
    private static readonly CostSpellFilter Human = new CostSpellFilter.Subtype(CardSubtype.Human);
    private static readonly CostAmount DomainTypes = new CostAmount.BasicLandTypes();

    // Whole paragraphs. The grammar can describe them and the named factories materialize them.
    private static readonly (string Text, int Factor, CostAmount Amount)[] ZoneClauses =
    [
        ("Domain — This spell costs {1} less to cast for each basic land type among lands you control.", 1, DomainTypes),
        ("Domain — This spell costs {2} less to cast for each basic land type among lands you control.", 2, DomainTypes),
        ("This spell costs {1} less to cast for each card type among cards in your graveyard.", 1, new CostAmount.GraveyardCardTypes()),
        ("This spell costs {1} less to cast for each creature card in your graveyard.", 1,
            new CostZoneAmount(CostZoneScope.Own, CostZoneMeasure.Count, Creature, Zone: ZoneType.Graveyard)),
        ("This spell costs {1} less to cast for each instant and sorcery card in your graveyard.", 1,
            new CostZoneAmount(CostZoneScope.Own, CostZoneMeasure.Count, new CostSpellFilter.Either(
                new CostSpellFilter.Type(CardType.Instant), new CostSpellFilter.Type(CardType.Sorcery), UsesAnd: true), Zone: ZoneType.Graveyard)),
        ("If there are ten or more creature cards total in all graveyards, this spell costs {6} less to cast.", 6,
            new CostZoneAmount(CostZoneScope.All, CostZoneMeasure.Count, Creature, Zone: ZoneType.Graveyard, AtLeast: 10)),
        ("This spell costs {1} less to cast if you control a Spirit. It also costs {1} less to cast if you control an enchantment.", 1,
            new CostAmount.Sum(Presence(new CostSpellFilter.Subtype(CardSubtype.Spirit)), Presence(new CostSpellFilter.Type(CardType.Enchantment)))),
        ("This spell costs {1} less to cast if an opponent controls no basic lands.", 1,
            new CostAmount.OpponentWithout(Presence(new CostSpellFilter.Both(
                new CostSpellFilter.Type(CardType.Land), new CostSpellFilter.Supertype(CardSupertype.Basic))))),
        (HumanAndNonHuman, 2, new CostAmount.Both(Presence(new CostSpellFilter.Both(Creature, Human)),
            Presence(new CostSpellFilter.Both(Creature, new CostSpellFilter.Except(Human))))),
        (Otter, 1, Presence(new CostSpellFilter.Subtype(CardSubtype.Otter))),
    ];

    private static CostZoneAmount Presence(CostSpellFilter filter) => new(CostZoneScope.Own, CostZoneMeasure.Count, filter, AtLeast: 1);

    private static CostModifierDef? ReadZoneReduction(string line)
    {
        foreach (var (text, factor, amount) in ZoneClauses)
            if (text == line) return SpellReduction(factor, amount);
        return null;
    }

    internal static CostModifierDef? ReadDomainReduction(string line) =>
        ReadZoneReduction(line) is { Amount: CostAmount.BasicLandTypes } frame ? frame : null;

    // The fallback/template route only consumes the two proved draw spells' cost paragraphs.
    private static CostModifierDef? ReadDrawReduction(string line) =>
        line is HumanAndNonHuman or Otter ? ReadZoneReduction(line) : null;

    private static string? RenderZoneReduction(CostModifierDef node)
    {
        foreach (var (text, factor, amount) in ZoneClauses)
            if (factor == node.Generic && amount == node.Amount) return text;
        return null;
    }
}
