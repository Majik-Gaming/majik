using System.Text.RegularExpressions;
using Majik.Core.Cards.Types;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

public sealed partial class AffectedGroupFamily
{
    private static readonly ObjectFilter Outlaws = SubtypeClasses.Outlaws
        .Select(ObjectFilter.Is).Aggregate((left, right) => left | right);
    private static readonly Regex LiveManaValue = new(@"^with mana value (?<count>[0-9]+) or (?<bound>less|greater)$",
        RegexOptions.CultureInvariant);
    internal const string OfTheChosenType = "of the chosen type";
    internal const string OfTheChosenColor = "of the chosen color";

    private static readonly Regex ManyCounters = new(@"^(?<count>[a-z]+) or more (?<name>.+) counters$",
        RegexOptions.CultureInvariant);

    // CR 205.2b. Adjoining permanent types both describe the same object, in the order printed.
    internal static ObjectFilter? ReadPermanentTypePair(string noun)
    {
        var split = noun.IndexOf(' ');
        if (split < 1 || PermanentType(noun[..split]) is not { } first
            || PermanentType(noun[(split + 1)..]) is not { } second || first == second) return null;
        return ObjectFilter.Is(first) & ObjectFilter.Is(second);

        static CardType? PermanentType(string word) =>
            word == "creature" ? CardType.Creature : CardTypeNamed(word, each: true);
    }

    /// <summary>A live subject can have several arms. A shared rider applies to all of them (CR 109.5, 611.3a).</summary>
    internal static ObjectFilter? ReadLiveDeclarationGroup(string text, bool each)
    {
        if (text.Length == 0 || text.Contains("  ", StringComparison.Ordinal)) return null;
        if (ReadLiveArm(text, each) is { } single) return single;

        const string joined = " and ";
        if (text.IndexOf(joined, StringComparison.Ordinal) is var split && split > 0
            && text[..split] is "~" or "this creature" or "This creature"
            && ReadLiveArm(text[(split + joined.Length)..], each: false) is { } rest)
            return !ObjectFilter.Other | rest;

        var arms = SplitList(text, "and");
        if (arms is null) return null;
        var tail = arms[^1];
        var controller = ReadTrailingController(ref tail);
        var shared = controller is not null && !arms[..^1].Any(HasController);
        if (shared) arms[^1] = tail;
        var other = shared && arms[0].StartsWith("Other ", StringComparison.OrdinalIgnoreCase);
        if (other) arms[0] = arms[0][6..];

        // "Slivers and artifact creatures" coordinates two complete nouns. A list such as
        // "Officers, ... and Spacecraft creatures" has a single creature noun shared by its subtypes.
        var creatureList = arms[^1].EndsWith(" creatures", StringComparison.Ordinal)
            && arms[..^1].All(a => SubtypeByPlural(a) is not null)
            && SubtypeByPlural(arms[^1][..^" creatures".Length]) is not null;
        ObjectFilter? union = null;
        for (var index = 0; index < arms.Length; index++)
        {
            var arm = arms[index];
            if (index == 0 && arms.Length == 2 && arms[1].EndsWith(" creatures", StringComparison.Ordinal)
                && Modifier(SliceInfo.Lower(arm)) is not null)
                arm += " creatures";
            var member = creatureList
                ? ObjectFilter.Is(SubtypeByPlural(arm.EndsWith(" creatures", StringComparison.Ordinal)
                    ? arm[..^" creatures".Length] : arm)!.Value)
                : ReadLiveArm(arm, each);
            if (member is null) return null;
            union = union is null ? member : union | member;
        }
        if (creatureList) union = Creature & union!;
        if (other) union = union! & ObjectFilter.Other;
        return shared ? union! & controller! : union;
    }

    private static ObjectFilter? ReadLiveArm(string text, bool each)
    {
        if (text.Length == 0) return null;
        var words = text.Split(' ');
        if (!IsTypeWord(words[0].TrimEnd(','))) words[0] = SliceInfo.Lower(words[0]);
        var phrase = new Phrase(text, null);
        return Group(words, each, phrase, Grammar.Engine.Start(), declaration: true, sweep: true, withoutKeyword: true)
            ?? ReadLiveQualifiedArm(words, each, phrase);
    }

    private static ObjectFilter? ReadLiveQualifiedArm(string[] words, bool each, Phrase phrase)
    {
        var i = 0;
        if (!each && words[i] == "all") i++;
        var other = i < words.Length && words[i] == "other";
        if (other) i++;

        ObjectFilter? modifiers = null;
        while (i + 1 < words.Length && LiveModifier(words[i], words[i + 1]) is { } modifier)
        {
            modifiers = modifiers is null ? modifier : modifiers & modifier;
            i++;
        }

        ObjectFilter filter;
        if (i < words.Length && words[i] == (each ? "commander" : "commanders"))
        {
            filter = StaticClause.StatusFilter("commander")!;
            i++;
        }
        else if (i < words.Length && words[i] == (each ? "token" : "tokens"))
        {
            filter = ObjectFilter.Token;
            i++;
        }
        else if (i < words.Length && words[i] == (each ? "outlaw" : "outlaws"))
        {
            filter = Outlaws;
            i++;
        }
        else if (i + 2 < words.Length && words[i + 2] == (each ? "creature" : "creatures")
            && PermanentSubtype(words[i]) is { } first && PermanentSubtype(words[i + 1]) is { } second
            && SubtypeClasses.Creatures.Contains(first) && SubtypeClasses.Creatures.Contains(second))
        {
            filter = Creature & ObjectFilter.Is(first) & ObjectFilter.Is(second);
            i += 3;
        }
        else
        {
            if (Member(words, ref i, each, sweep: true, declaration: true) is not { } member) return null;
            filter = member.Filter;
        }
        if (other) filter &= ObjectFilter.Other;
        if (modifiers is not null) filter &= modifiers;

        var tail = string.Join(' ', words[i..]);
        var controller = ControllerPhrase.ReadGroupRider(ref tail) ?? ReadTrailingController(ref tail);
        if (controller is not null) filter &= controller;
        if (tail.Length == 0) return filter;
        var qualifier = ReadLiveQualifier(tail, each, phrase);
        return qualifier is null ? null : filter & qualifier;
    }

    private static ObjectFilter? LiveModifier(string word, string next) => word switch
    {
        "multicolored" => ObjectFilter.Multicolored,
        "land" or "enchantment" when next is "creature" or "creatures" => ObjectFilter.Is(
            word == "land" ? CardType.Land : CardType.Enchantment),
        "nonlegendary" => !ObjectFilter.Is(CardSupertype.Legendary),
        "attacking" => ObjectFilter.Attacking,
        "commander" when next is "creature" or "creatures" => StaticClause.StatusFilter(word),
        "tapped" or "untapped" or "equipped" or "enchanted" or "modified" => StaticClause.StatusFilter(word),
        _ when next is "artifact" or "artifacts" or "enchantment" or "enchantments" or "land" or "lands"
            or "token" or "tokens" or "creature" or "creatures" || Modifier(next) is not null =>
            word == "snow" ? ObjectFilter.Is(CardSupertype.Snow) : SweepModifier(word) ?? Modifier(word),
        _ => null,
    };

    private static ObjectFilter? ReadLiveQualifier(string tail, bool each, Phrase phrase)
    {
        if (LiveManaValue.Match(tail) is { Success: true } mana && Number(mana.Groups["count"].Value) is { } value)
            return mana.Groups["bound"].Value == "less"
                ? ObjectFilter.PermanentManaValueAtMost(value) : ObjectFilter.PermanentManaValueAtLeast(value);

        // CR 607.2d: what the source chose as it entered. Its card has the line that chooses it (StaticBonusFamily).
        if (tail == OfTheChosenType) return ObjectFilter.OfChosenCreatureType;
        if (tail == OfTheChosenColor) return ObjectFilter.OfChosenColor;

        if (tail == (each ? "with a counter on it" : "with counters on them"))
            return ObjectFilter.HasCounters();

        const string with = "with ";
        var counterTail = each ? " counter on it" : " counters on them";
        if (tail.StartsWith(with, StringComparison.Ordinal) && tail.EndsWith(counterTail, StringComparison.Ordinal))
        {
            if (each && tail.StartsWith("with a ", StringComparison.Ordinal)
                && CounterWords.ForDoubling(tail["with a ".Length..^counterTail.Length]) is { } one)
                return ObjectFilter.HasCounters(one.Counter);
            if (!each && CounterWords.ForDoubling(tail[with.Length..^counterTail.Length]) is { } several)
                return ObjectFilter.HasCounters(several.Counter);
            if (!each && ManyCounters.Match(tail[with.Length..^" on them".Length]) is { Success: true } many
                && Array.IndexOf(KeywordActionLineFamily.Words, many.Groups["count"].Value) is >= 2 and var total
                && CounterWords.ForDoubling(many.Groups["name"].Value) is { } kind)
                return ObjectFilter.HasCounters(kind.Counter, total);
        }

        const string thatAre = "that are ";
        const string orTokens = " and/or tokens";
        if (!each && tail.StartsWith(thatAre, StringComparison.Ordinal) && tail.EndsWith(orTokens, StringComparison.Ordinal)
            && SubtypeByPlural(tail[thatAre.Length..^orTokens.Length]) is { } kindOfToken)
            return ObjectFilter.Is(kindOfToken) | ObjectFilter.Token;

        const string thatIs = "that's ";
        if (each && tail.StartsWith(thatIs, StringComparison.Ordinal)
            && SplitList(tail[thatIs.Length..], "or") is { } choices)
        {
            ObjectFilter? filter = null;
            foreach (var choice in choices)
            {
                var at = choice.IndexOf(' ');
                var noun = at < 0 ? choice : choice[(at + 1)..];
                if (PermanentSubtype(noun) is not { } subtype
                    || (at >= 0 && choice[..at] != LineText.Article(noun)) || (at < 0 && filter is null)) return null;
                var member = ObjectFilter.Is(subtype);
                filter = filter is null ? member : filter | member;
            }
            return filter;
        }
        return SweepQualifier(tail, each, phrase);
    }

    private static string[]? SplitList(string words, string conjunction)
    {
        var join = $" {conjunction} ";
        if (!words.Contains(join, StringComparison.Ordinal)) return null;
        var parts = words.Split(["," + join, join, ", "], StringSplitOptions.None);
        var printed = parts.Length == 2 ? string.Join(join, parts) : string.Join(", ", parts[..^1]) + "," + join + parts[^1];
        return printed == words && parts.Distinct(StringComparer.Ordinal).Count() == parts.Length ? parts : null;
    }

    private static bool HasController(string words) => ReadTrailingController(ref words) is not null;

    private static ObjectFilter? ReadTrailingController(ref string words)
    {
        foreach (var rider in (ReadOnlySpan<string>)[ControllerPhrase.Yours, ControllerPhrase.Different, ControllerPhrase.OpposingPlural])
        {
            if (words.Length <= rider.Length || words[^(rider.Length + 1)] != ' '
                || !words.EndsWith(rider, StringComparison.Ordinal)) continue;
            words = words[..^(rider.Length + 1)];
            var tail = rider;
            return ControllerPhrase.ReadGroupRider(ref tail);
        }
        return null;
    }
}
