using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;

namespace Majik.Core.CardText.Families;

internal static partial class StaticClause
{
    private const string AnotherAuraAttached = "another Aura is attached to ";
    private const string NamedEquipment = "an Equipment named ";
    private const string EquippedToYourCreature = " is attached to a creature you control";

    internal static string? AttachmentInGuard(string words)
    {
        if (words.StartsWith(AnotherAuraAttached, StringComparison.Ordinal)) return words[AnotherAuraAttached.Length..];
        var isAt = words.IndexOf(" is ", StringComparison.Ordinal);
        return isAt > 0 ? words[..isAt] : null;
    }

    // CR 109.5, 301.5f, 303.4m. An attached clause can ask about the source's controller or the object it is on.
    // The latter is the candidate selected by AttachedTo; the former keeps the ability source as its subject.
    internal static ObjectFilter? ReadAttachmentGuard(string words, string subject)
    {
        if (AttachmentQualityOf(words, subject) is { } quality) return quality;
        if (words == AnotherAuraAttached + subject)
            return ObjectFilter.HasAttached(ObjectFilter.Is(CardSubtype.Aura) & ObjectFilter.Other);
        if (words is "its controller controls another creature" or "its controller controls no other creatures")
        {
            var otherCreature = ObjectFilter.Is(CardType.Creature) & !ObjectFilter.AttachedHost;
            var hasAnother = ObjectFilter.YouControlA(otherCreature);
            return new ObjectFilter.ReadAsController(words == "its controller controls another creature" ? hasAnother : !hasAnother);
        }
        if (words.StartsWith(NamedEquipment, StringComparison.Ordinal)
            && words.EndsWith(EquippedToYourCreature, StringComparison.Ordinal)
            && words.Length > NamedEquipment.Length + EquippedToYourCreature.Length)
        {
            var name = words[NamedEquipment.Length..^EquippedToYourCreature.Length];
            if (!char.IsUpper(name[0]) || name.Any(c => !(char.IsLetterOrDigit(c) || c is ' ' or '-' or '\'' or '’' or ',')))
                return null;
            var host = new ObjectFilter.AttachedToMatching(ObjectFilter.Is(CardType.Creature) & ObjectFilter.YouControl);
            var witness = ObjectFilter.Is(CardSubtype.Equipment) & (ObjectFilter.Named(name) & host);
            return new ObjectFilter.SourceMatches(ObjectFilter.OnTheBattlefield(witness));
        }
        if (ReadCondition(words, null) is { } condition
            && (AsksOnlyPlayerFacts(condition) || condition is ConditionDef.YourTurn or ConditionDef.YouControl
                or ConditionDef.YouControlAtLeast or ConditionDef.YouControlBoth or ConditionDef.OpponentControls
                or ConditionDef.GraveyardCount)
            && condition.AsFilter() is { } guard && LegalAttachmentGuard(guard))
            return new ObjectFilter.SourceMatches(guard);

        // Snow Devil joins a bearer status to a separate question about the Aura's controller.
        var and = words.IndexOf(" and ", StringComparison.Ordinal);
        return and > 0 && AttachmentQualityOf(words[..and], subject) is { } left
            && ReadAttachmentGuard(words[(and + 5)..], subject) is ObjectFilter.SourceMatches right ? left & right : null;
    }

    internal static bool LegalAttachmentGuard(ObjectFilter guard)
    {
        // A bonus in 6 or 7c can read finalized types and color from 4 and 5 (CR 613.1, 613.4).
        const CharacteristicSet later = CharacteristicSet.Abilities | CharacteristicSet.Power | CharacteristicSet.Toughness;
        return (guard.Reads & later) == 0 && LiveDefinition.SupportsStatic(guard);
    }

    private static ObjectFilter? AttachmentQualityOf(string words, string subject)
    {
        string quality;
        if (words.StartsWith("it's ", StringComparison.Ordinal)) quality = words[5..];
        else if (words.StartsWith(subject + " is ", StringComparison.Ordinal)) quality = words[(subject.Length + 4)..];
        else return null;

        return quality switch
        {
            "legendary" => ObjectFilter.Is(CardSupertype.Legendary),
            "attacking" => ObjectFilter.Attacking,
            "blocking" => new ObjectFilter.Blocking(),
            "untapped" => !ObjectFilter.Tapped,
            "tapped" => ObjectFilter.Tapped,
            "white" => ObjectFilter.Is(ManaColor.White),
            "blue" => ObjectFilter.Is(ManaColor.Blue),
            "black" => ObjectFilter.Is(ManaColor.Black),
            "red" => ObjectFilter.Is(ManaColor.Red),
            "green" => ObjectFilter.Is(ManaColor.Green),
            _ when YouControlFamily.ReadAlternatives(quality) is ObjectFilter.Or(
                ObjectFilter.HasCardSubtype, ObjectFilter.HasCardSubtype) types => types,
            _ => PermanentNounFamily.ReadWords(quality) is { } noun
                && (noun.Reads & ~(CharacteristicSet.Types | CharacteristicSet.Subtypes)) == 0
                && PermanentNounFamily.Print(noun) == quality ? noun : null,
        };
    }
}
