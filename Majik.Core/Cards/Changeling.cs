using Majik.Core.Effects;

namespace Majik.Core.Cards;

/// <summary>
/// CR 702.73a — changeling is a characteristic-defining ability: "this object is every creature type". It works in
/// every zone (CR 604.3) and applies first in layer 4 (CR 613.3), so the types are the card's own printed subtypes,
/// written as the card is built, the way devoid writes its colour (CR 702.114). Every reader of a card's subtypes
/// then answers for hand, library, graveyard, stack and battlefield; a later layer-4 effect ("loses all creature
/// types") still applies over them, losing all abilities in layer 6 does not undo them (CR 613.1d, 613.1f), and a
/// copy takes them with the other copiable values (CR 707.2). A changeling another object grants is no
/// characteristic-defining ability (CR 604.3a) and is not this: it is an ordinary layer-4 effect.
/// </summary>
public static class Changeling
{
    /// <summary>The keyword marker's name.</summary>
    public const string Keyword = "Changeling";

    private const string InWords = " is every creature type";

    /// <summary>Whether the rules text of the face named <paramref name="name"/> gives it the ability as its own
    /// (CR 604.3a): the line that is the keyword, or "&lt;name> is every creature type". Reminder text is not rules
    /// text (CR 207.2), and a level band's line holds only at that level (CR 711.2).</summary>
    internal static bool IsPrintedOn(string name, string? oracle)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (oracle is null
            || !oracle.Contains(Keyword, StringComparison.Ordinal) && !oracle.Contains(InWords, StringComparison.Ordinal))
            return false;
        var text = oracle.AsSpan();
        foreach (var range in text.Split('\n'))
        {
            var line = text[range].Trim();
            if (line.StartsWith("LEVEL ", StringComparison.Ordinal)) return false;
            var reminder = line.IndexOf('(');
            if (reminder >= 0) line = line[..reminder].TrimEnd();
            if (line.SequenceEqual(Keyword)) return true;
            if (line.StartsWith(name, StringComparison.Ordinal) && line[name.Length..].TrimEnd('.').SequenceEqual(InWords))
                return true;
        }
        return false;
    }

    /// <summary>Define <paramref name="card"/> as every creature type (CR 205.3m), beside the subtypes it prints.</summary>
    internal static void Define(Card card) => card.AddSubtypes(CreatureTypes.AllSubtypes);

    /// <summary>Whether the card was built with every creature type, whatever it is now.</summary>
    public static bool IsEveryCreatureType(ICard card)
    {
        ArgumentNullException.ThrowIfNull(card);
        return card is Card concrete && concrete.IsBuiltWithSubtypes(CreatureTypes.AllSubtypes);
    }
}
