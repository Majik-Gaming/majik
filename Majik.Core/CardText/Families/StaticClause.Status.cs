using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

internal static partial class StaticClause
{
    private static readonly (string Word, ObjectFilter Filter)[] StatusWords =
    [
        ("tapped", ObjectFilter.Tapped),
        ("untapped", !ObjectFilter.Tapped),
        ("equipped", ObjectFilter.HasAttached(ObjectFilter.Is(CardSubtype.Equipment))),
        ("enchanted", ObjectFilter.Enchanted),
        ("modified", ObjectFilter.Modified),
        ("commander", new ObjectFilter.IsCommander()),
    ];

    internal static ObjectFilter? StatusFilter(string word)
    {
        foreach (var entry in StatusWords)
            if (entry.Word == word) return entry.Filter;
        return null;
    }

    internal static string? StatusWord(ObjectFilter filter)
    {
        foreach (var entry in StatusWords)
            if (entry.Filter.Equals(filter)) return entry.Word;
        return null;
    }

    internal static ObjectFilter? StatusQualifier(string text, bool each)
    {
        var prefix = each ? "that's " : "that are ";
        if (!text.StartsWith(prefix, StringComparison.Ordinal)) return null;
        var status = text[prefix.Length..];
        if (status == "enchanted or equipped")
            return StatusFilter("enchanted")! | StatusFilter("equipped")!;
        return status == "commander" ? null : StatusFilter(status);
    }

    // CR 611.3a, 702.131d: "they" inherits the preceding chosen group; only the grant needs the blessing.
    internal static (GroupBonus First, GroupBonus Second)? ReadChosenContinuation(string line)
    {
        const string separator = ". As long as you have the city's blessing, they also have ";
        var split = line.IndexOf(separator, StringComparison.Ordinal);
        if (split < 0 || !line.EndsWith('.') || ReadGroupBonus(line[..(split + 1)]) is not { Size: not null, Condition: null } first
            || !first.Keywords.IsEmpty || !StaticBonusFamily.GroupTerms.Has(first.Members.Filter, ObjectFilter.OfChosenCreatureType)
            || StaticBonusFamily.KeywordsOf(line[(split + separator.Length)..^1]) is not { } keywords)
            return null;

        var second = new GroupBonus(first.Members, ObjectFilter.YouHaveTheCitysBlessing, null, keywords,
            $"{first.Printed[..^1]}{separator}{StaticBonusFamily.List(keywords)}.");
        return second.Printed == line ? (first, second) : null;
    }

    // CR 611.3a, 613.1d: these suffixes test each recipient at the layer where the group uses it.
    private static ObjectFilter? RecipientStatus(string words) => words switch
    {
        "it's a creature" => ObjectFilter.Is(CardType.Creature),
        "it's not attacking" => !ObjectFilter.Attacking,
        _ => null,
    };

    internal static ConditionDef? ReadModifiedSource(string words, CardData.CardEntity? card) =>
        words == "it's modified" || words.EndsWith(" is modified", StringComparison.Ordinal)
            && IsSource(words[..^" is modified".Length], card)
            ? new ConditionDef.StaticStatus(StaticStatusKind.Modified) : null;
}
