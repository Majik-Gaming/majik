using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>CR 301.5, 303.4, 611.3a. The current host or a group selected when a static rule is asked.</summary>
internal static class StaticRuleSubject
{
    internal static Selector? Host(string subject) => subject switch
    {
        "Enchanted creature" or "Equipped creature" => Selector.AttachedToMatching(ObjectFilter.Is(CardType.Creature)),
        "Enchanted artifact" => Selector.AttachedToMatching(ObjectFilter.Is(CardType.Artifact)),
        "Enchanted land" => Selector.AttachedToMatching(ObjectFilter.Is(CardType.Land)),
        "Enchanted permanent" => Selector.AttachedTo,
        _ => null,
    };

    internal static bool HasAttachmentType(CardEntity card, string subject)
    {
        var types = TypeLineParser.Parse(card.TypeLine).Subtypes;
        return subject == "Equipped creature" ? types.Contains(CardSubtype.Equipment)
            // A Licid's restriction is dormant until it has a host.
            : types.Contains(CardSubtype.Aura) || types.Contains(CardSubtype.Licid);
    }

    internal static ZoneSelector? Group(string subject, bool modifiers = false, bool attackGroup = false)
    {
        if (attackGroup && subject == "All creatures") subject = "Creatures";
        if (AffectedGroupFamily.ReadDeclarationGroup(subject, modifiers, opposingSides: attackGroup) is not { } selector
            || AffectedGroupFamily.PrintDeclarationGroup(selector.Filter, modifiers) is not { Length: > 0 } printed
            || char.ToUpperInvariant(printed[0]) + printed[1..] != subject
            || WriteGroupFilter(selector.Filter) is null) return null;
        return selector;
    }

    // The relative power belongs to the source of this static declaration rule (CR 509.1b, 613.11).
    private static string? WriteGroupFilter(ObjectFilter filter) =>
        filter is ObjectFilter.And { A: ObjectFilter.HasCardType { Type: CardType.Creature }, B: ObjectFilter.LowerPowerThanSource }
            ? new DefinitionSourceWriter(string.Empty).Filter(filter)
            : TargetSpecSource.WriteFilter(filter);

    internal static string? Write(Selector selector, bool modifiers = false, bool attackGroup = false) => selector switch
    {
        AttachedToSelector host when host == Selector.AttachedTo => "Selector.AttachedTo",
        AttachedToSelector { Filter: ObjectFilter.HasCardType { Type: CardType.Creature or CardType.Artifact or CardType.Land } type }
            => $"Selector.AttachedToMatching({TargetSpecSource.WriteFilter(type)})",
        ZoneSelector { Zone: ZoneType.Battlefield } zone
            when AffectedGroupFamily.PrintDeclarationGroup(zone.Filter, modifiers) is { } group
                && AffectedGroupFamily.ReadDeclarationGroup(group, modifiers, opposingSides: attackGroup) == zone
                && WriteGroupFilter(zone.Filter) is { } filter => $"Selector.Permanents({filter})",
        _ => null,
    };
}
