using System.Text.RegularExpressions;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

public sealed partial class StaticBaseAndTypeFamily
{
    private const string Linked = "linked ";
    private const string OwnAuras = " that are enchanted by Auras you control";

    [GeneratedRegex(@"^(?<group>.+?) (?<body>(?:have |lose |are [A-Z][a-z]+ in addition to ).+\.)$",
        RegexOptions.CultureInvariant)]
    private static partial Regex LinkedGroupWords();

    private sealed record LinkedGroup(string Text, ObjectFilter Group, LayerPart[] Parts);

    private static LineReading? ReadLinkedGroup(string line)
    {
        if (!line.Contains(Base, StringComparison.Ordinal)) return null;
        var reading = new LineReading(FamilyName, Linked + line.Replace(",", "%2C", StringComparison.Ordinal));
        return ParseLinkedGroup(reading)?.Text == line ? reading : null;
    }

    private static LinkedGroup? ParseLinkedGroup(LineReading reading)
    {
        if (reading is not { Family: FamilyName, Self: null, Rest: null }
            || !reading.Parameters.StartsWith(Linked, StringComparison.Ordinal)) return null;
        var line = reading.Parameters[Linked.Length..].Replace("%2C", ",", StringComparison.Ordinal);
        if (LinkedGroupWords().Match(line) is not { Success: true } words
            || ReadLinkedSubject(words.Groups["group"].Value) is not { } subject
            || StaticClause.ReadTransformParts(words.Groups["body"].Value, plural: true) is not { } parts
            || !IsLinkedGroup(parts)) return null;
        if (!CreatureGroup(subject) || (subject.Reads & (CharacteristicSet.Power | CharacteristicSet.Toughness
            | CharacteristicSet.Abilities)) != 0) return null;
        return new(line, subject, parts);
    }

    private static ObjectFilter? ReadLinkedSubject(string words)
    {
        // The Aura's controller is tested on the linked permanent, independently of the creature (CR 109.5).
        if (words.EndsWith(OwnAuras, StringComparison.Ordinal))
            return Group(words[..^OwnAuras.Length]) is { } bearer
                ? bearer & ObjectFilter.HasAttached(ObjectFilter.Is(CardSubtype.Aura) & ObjectFilter.YouControl) : null;
        return Group(words) ?? AffectedGroupFamily.ReadLiveDeclarationGroup(words, each: false);
    }

    private static bool CreatureGroup(ObjectFilter filter) => filter switch
    {
        ObjectFilter.HasCardType { Type: CardType.Creature } => true,
        ObjectFilter.HasCardSubtype(var type) => CreatureTypes.IsCreatureType(type),
        ObjectFilter.And(var a, var b) => CreatureGroup(a) || CreatureGroup(b),
        ObjectFilter.Or(var a, var b) => CreatureGroup(a) && CreatureGroup(b),
        _ => false,
    };

    private static bool IsLinkedGroup(ReadOnlySpan<LayerPart> parts) => parts is
        [LayerPart.Abilities { Change: AbilityChange.AddAbilities or AbilityChange.RemoveAllAbilities }, LayerPart.PtSet]
        or [LayerPart.Type { Change: TypeChange.AddTypes { Types.IsEmpty: true, Supertypes.IsEmpty: true } },
            LayerPart.Abilities { Change: AbilityChange.AddAbilities }, LayerPart.PtSet];
}
