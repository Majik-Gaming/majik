using System.Globalization;
using System.Text.RegularExpressions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Zones;
using Majik.Core.CardText.Families;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.ValueObjects;

namespace Majik.Core.CardText;

/// <summary>
/// CR 707.9 — the one reader and writer of the words after "except" in a copy instruction, without the final period.
/// It knows these clauses, joined as a printed list: "its name is [the card's own name]", "it's legendary in addition to
/// its other types", "it's a N/N [subtypes] [card types] (with [keyword]) in addition to its other types", "it's a[n]
/// [card type] in addition to its other types", "it has [keyword]" and "it isn't legendary" (CR 707.9a, 707.9b). "The
/// token" is read as "it" where it is the subject of the last two. The quoted ability may define both stats by a count
/// (CR 604.3). Independent quoted abilities are bound to each copy (CR 707.9a).
/// </summary>
internal static partial class CopyExceptionPhrase
{
    private const string Legendary = "it's legendary in addition to its other types";
    private const string Addition = " in addition to its other types";
    private const string NotLegendary = "it isn't legendary";
    private const string Has = "it has ";
    private const string CountedSize = "it has \"This creature's power and toughness are each equal to the number of ";
    private const string EndQuote = ".\"";

    private static Quantity? ReadCountedSize(string clause) =>
        clause.StartsWith(CountedSize, StringComparison.Ordinal) && clause.EndsWith(EndQuote, StringComparison.Ordinal)
            ? CountNoun.Read(clause[CountedSize.Length..^EndQuote.Length], plural: true)
            : null;

    private static string? CountedSizeWords(Quantity count) =>
        CountNoun.Print(count, plural: true) is { } noun ? CountedSize + noun + EndQuote : null;

    [GeneratedRegex(@"\Ait's an? (?<type>artifact|creature|enchantment|land)" + Addition, RegexOptions.CultureInvariant)]
    private static partial Regex OneType();

    // "it's a Robot artifact in addition to its other types": types with no size (CR 205.1b).
    [GeneratedRegex(@"\Ait's an? (?<subtypes>(?:[A-Z][a-z]+ )+)"
        + "(?<types>(?:(?:artifact|creature|enchantment|land) )*(?:artifact|creature|enchantment|land))" + Addition,
        RegexOptions.CultureInvariant)]
    private static partial Regex Typed();

    [GeneratedRegex(@"\Ait's an? (?<power>0|[1-9][0-9]?)/(?<toughness>0|[1-9][0-9]?) (?<subtypes>(?:[A-Z][a-z]+ )+)"
        + "(?<types>(?:(?:artifact|creature|enchantment|land) )*(?:artifact|creature|enchantment|land))"
        + @"(?: with (?<keyword>[a-z]+(?: strike)?))?" + Addition + @"\z", RegexOptions.CultureInvariant)]
    private static partial Regex Body();

    /// <summary>The exceptions <paramref name="words"/> state on the card <paramref name="ownName"/>, or null.</summary>
    internal static CopyExceptionsDef? Read(string words, string ownName, CopyExceptionWording? wording = null, bool allowKeeper = false)
    {
        var unread = new List<string>();
        var result = ReadClauses(Canonical(words), ownName, unread, entry: false, allowKeeper).Except;
        return result is not null && unread.Count == 0 && Write(result, ownName, wording) == Canonical(words)
            ? result : null;
    }

    internal static EntersAsCopy ReadEntry(string words, string ownName, List<string> unread)
    {
        var (except, counters, ownDonor, plusOne, loyalty) = ReadClauses(words, ownName, unread, entry: true);
        return new(new CopySources(ZoneType.Battlefield, CopyFrom.Anyone, []),
            except?.ToExceptions() ?? new CopyExceptions(), PlusOneCounterIfCreature: plusOne, LoyaltyCounterIfPlaneswalker: loyalty)
        {
            EntryCounters = counters,
            CounterIfOwnDonor = ownDonor,
        };
    }

    internal const string CreatureCounter = "it enters with an additional +1/+1 counter on it if it's a creature";
    internal const string WalkerCounter = "it enters with an additional loyalty counter on it if it's a planeswalker";
    internal const string ChosenXCounter = "it enters with X additional +1/+1 counters on it";
    internal const string ChosenShield = "it enters with a shield counter on it if you control that creature";

    // Separate punctuation only outside a quoted ability. "Haste and dethrone" is one keyword clause.
    [GeneratedRegex(@"""[^""]*""|, (?:and )?| and (?=(?:it|it's|he|he's|she|she's|has|is)\b)",
        RegexOptions.CultureInvariant)]
    private static partial Regex ClauseBoundary();

    [GeneratedRegex(@"\A(?<head>it's|he's|she's|is) (?:(?<article>an?) )?(?:(?<power>[0-9]+?)/(?<toughness>[0-9]+)(?: |\z))?"
        + @"(?<types>[A-Za-z ]*?)(?: with (?<keyword>[a-z]+(?: strike| [0-9]+)?))?"
        + @"(?: in addition to (?:its|his|her) other (?:creature )?types)?\z", RegexOptions.CultureInvariant)]
    private static partial Regex TypeClause();

    private static (CopyExceptionsDef? Except, Seq<EntryCounterDef> Counters, CounterType? OwnDonor, bool PlusOne, bool Loyalty)
        ReadClauses(string words, string ownName, List<string> unread, bool entry, bool allowKeeper = false)
    {
        string? name = null;
        (int, int)? size = null;
        Quantity? count = null;
        Seq<ManaColor>? colors = null;
        List<CardType> types = [], setTypes = [];
        List<CardSubtype> subtypes = [];
        List<CardSupertype> supers = [];
        List<string> keywords = [];
        List<FrameDef> abilities = [];
        List<EntryCounterDef> counters = [];
        CounterType? ownDonor = null;
        bool notLegendary = false, plusOne = false, loyalty = false, keepAbility = false;
        var text = ownName.Length > 0 ? words.Replace("name is " + ownName, "name is ~", StringComparison.Ordinal) : words;
        if (text.Length == 0) return default;

        foreach (var clause in Clauses(text))
        {
            if (clause.StartsWith("if ", StringComparison.Ordinal))
            {
                // A qualification governs the following text as well.
                unread.Add(text);
                break;
            }
            if (clause is "its name is ~" or "his name is ~" or "her name is ~") name = ownName;
            else if (clause is NotLegendary) notLegendary = true;
            else if (allowKeeper && clause == "it has this ability") keepAbility = true;
            else if (entry && clause is CreatureCounter) plusOne = true;
            else if (entry && clause is WalkerCounter) loyalty = true;
            else if (entry && clause is ChosenXCounter) counters.Add(new(CounterType.PlusOnePlusOne, new QuantityDef.X()));
            else if (entry && clause is ChosenShield) ownDonor = CounterType.Shield;
            else if (clause == "it loses all other card types" && setTypes.Count > 0) continue;
            else if (ReadCountedSize(clause) is { } counted && count is null && size is null) count = counted;
            else if (ReadColor(clause) is { } color && colors is null) colors = color;
            else if (ReadAbility(clause) is { } frame) abilities.Add(frame);
            else if (TryKeywords(clause, keywords)) continue;
            else if (!ReadType(clause, ref size, count, types, setTypes, subtypes, supers, keywords, entry ? unread : null))
                unread.Add(clause);
        }

        var except = name is null && size is null && count is null && colors is null && !notLegendary && !keepAbility
            && types.Count + setTypes.Count + subtypes.Count + supers.Count + keywords.Count + abilities.Count == 0
            ? null : new CopyExceptionsDef(name, size, new(types), new(subtypes), new(supers),
                notLegendary ? Seq.Of(CardSupertype.Legendary) : default, new(keywords), count,
                new(abilities), new(setTypes), colors, keepAbility);
        return (except, new(counters), ownDonor, plusOne, loyalty);
    }

    private static Seq<ManaColor>? ReadColor(string clause)
    {
        const string color = "it's ";
        if (!clause.StartsWith(color, StringComparison.Ordinal)) return null;
        var word = clause[color.Length..];
        if (word == "colorless") return default(Seq<ManaColor>);
        return Enum.TryParse<ManaColor>(word, ignoreCase: true, out var read)
            && read.ToString().ToLowerInvariant() == word && read is not (ManaColor.Colorless or ManaColor.Generic)
            ? Seq.Of(read) : null;
    }

    private static IEnumerable<string> Clauses(string words)
    {
        var start = 0;
        foreach (Match boundary in ClauseBoundary().Matches(words))
        {
            if (boundary.ValueSpan[0] == '"') continue;
            yield return words[start..boundary.Index];
            start = boundary.Index + boundary.Length;
        }
        yield return words[start..];
    }

    private static bool TryKeywords(string clause, List<string> keywords)
    {
        var text = clause.StartsWith(Has, StringComparison.Ordinal) ? clause[Has.Length..]
            : clause.StartsWith("has ", StringComparison.Ordinal) ? clause["has ".Length..] : null;
        if (text is null) return false;
        var names = text.Split(" and ").Select(SliceInfo.Sentence).ToArray();
        if (!names.All(name => KeywordWords(name) is not null)) return false;
        keywords.AddRange(names);
        return true;
    }

    private static bool ReadType(string clause, ref (int, int)? size, Quantity? count,
        List<CardType> types, List<CardType> setTypes, List<CardSubtype> subtypes, List<CardSupertype> supers, List<string> keywords,
        List<string>? unreadEntryAbilities)
    {
        if (TypeClause().Match(clause) is not { Success: true } part) return false;
        var fixedSize = part.Groups["power"].Success;
        var adds = clause.Contains(" in addition to ", StringComparison.Ordinal);
        var names = part.Groups["types"].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var ability = part.Groups["keyword"];
        var nextTypes = new List<CardType>();
        var nextSubtypes = new List<CardSubtype>();
        var nextSupers = new List<CardSupertype>();
        foreach (var word in names)
        {
            if (word == "and" && adds) continue;
            if (Enum.TryParse<CardType>(word, true, out var type) && type.ToString().ToLowerInvariant() == word) nextTypes.Add(type);
            else if (Enum.TryParse<CardSupertype>(word, true, out var super) && super.ToString().ToLowerInvariant() == word)
                nextSupers.Add(super);
            else if (SubtypeNames.TryParse(word, out var subtype) && SubtypeNames.Printed(subtype) == word) nextSubtypes.Add(subtype);
            else return false;
        }
        if (names.Length == 0 && !fixedSize || count is not null && fixedSize
            || !adds && names.Length > 0 && (nextTypes.Count == 0 || nextSupers.Count > 0)) return false;
        var keyword = ability.Success ? SliceInfo.Sentence(ability.Value) : null;
        var readsKeyword = keyword is not null && KeywordWords(keyword) is not null;
        // CR 205.1a, 707.9b: the legacy entry binder can still replace the type line
        // when the accompanying artifact ability has no binding. Keep the line incomplete.
        if (ability.Success && !readsKeyword
            && (unreadEntryAbilities is null || adds || fixedSize || nextTypes is not [CardType.Artifact])) return false;
        if (fixedSize)
        {
            if (!int.TryParse(part.Groups["power"].ValueSpan, CultureInfo.InvariantCulture, out var power)
                || !int.TryParse(part.Groups["toughness"].ValueSpan, CultureInfo.InvariantCulture, out var toughness)) return false;
            size = (power, toughness);
        }
        (adds ? types : setTypes).AddRange(nextTypes);
        subtypes.AddRange(nextSubtypes);
        supers.AddRange(nextSupers);
        if (readsKeyword) keywords.Add(keyword!);
        else if (ability.Success) unreadEntryAbilities!.Add(ability.Value);
        return true;
    }

    internal static FrameDef? ReadAbility(string clause) =>
        clause.StartsWith(Has + '"', StringComparison.Ordinal) && clause.EndsWith('"')
            ? QuotedAbility.ReadCopy(clause[(Has.Length + 1)..^1]) : null;

    internal static string? WriteAbility(FrameDef frame) =>
        QuotedAbility.PrintCopy(frame) is { } words ? $"{Has}\"{words}\"" : null;

    /// <summary>"The token has", "the token isn't" say what "it has", "it isn't" say.</summary>
    internal static string Canonical(string words) => words.Replace("the token has ", Has, StringComparison.Ordinal)
        .Replace("the token isn't ", "it isn't ", StringComparison.Ordinal);

    /// <summary>The words that state <paramref name="except"/> on the card <paramref name="ownName"/>, or null when it has
    /// none here.</summary>
    internal static string? Write(CopyExceptionsDef except, string ownName, CopyExceptionWording? wording = null)
    {
        if (except.Name is not null && except.Name != ownName) return null;
        if (except.RemoveSupertypes.Count > 0 && (except.RemoveSupertypes != Seq.Of(CardSupertype.Legendary)
            || except.AddSupertypes.Count > 0)) return null;
        if (except.AddSupertypes.Count > 0 && except.AddSupertypes != Seq.Of(CardSupertype.Legendary)) return null;

        if (except is { Name: not null, PowerToughness: null, CountedSize: null,
                    AddTypes.Count: 0, SetTypes.Count: 0, SetColors: null, KeepAbility: false,
                    RemoveSupertypes.Count: 0, AddKeywords.Count: 0, AddAbilities.Count: 0,
                    AddSubtypes: [var subtype], AddSupertypes: [CardSupertype.Legendary] }
            && CreatureTypes.IsCreatureType(subtype))
        {
            if (wording is { Her: true, His: true } or { NotLegendaryFirst: true } or { CreatureTypes: true }) return null;
            var possessive = wording?.Possessive ?? "its";
            var subject = wording?.Subject ?? "it";
            return $"{possessive} name is {ownName} and {subject}'s a legendary {SubtypeNames.Printed(subtype)} in addition to {possessive} other types";
        }
        var clauses = new List<string>(3);
        var sized = except.PowerToughness is not null;
        var first = wording?.NotLegendaryFirst == true;
        if (first && except.RemoveSupertypes.Count == 0) return null;
        // A wording that says nothing here is no wording of these exceptions.
        if (wording is { Entry: false, His: true } or { Entry: false, Her: true } && except.Name is null) return null;
        if (first) clauses.Add(NotLegendary);
        if (except.Name is not null) clauses.Add($"{wording?.Possessive ?? "its"} name is {except.Name}");
        if (except.AddSupertypes.Count > 0) clauses.Add(Legendary);
        if (except.SetTypes.Count > 0)
        {
            if (except.SetTypes is not [var type] || except.AddTypes.Count != 0 || sized) return null;
            var noun = string.Join(' ', except.AddSubtypes.Select(SubtypeNames.Printed)
                .Append(type.ToString().ToLowerInvariant()));
            clauses.Add($"it's {SliceInfo.Article(noun)} {noun}");
        }
        else if (sized)
        {
            if (except is { AddTypes.Count: 0, AddSubtypes.Count: 0, AddKeywords.Count: 0 } && wording?.Entry == true
                && except.PowerToughness is var (power, toughness))
                clauses.Add(string.Create(CultureInfo.InvariantCulture, $"{wording.Subject}'s {power}/{toughness}"));
            else
            {
                if (BodyWords(except) is not { } body) return null;
                clauses.Add(body);
            }
        }
        else if (except.AddSubtypes.Count > 0)
        {
            var typed = TypedWords(except);
            if (typed is null && wording?.Entry == true && except.AddTypes.Count == 0
                && except.AddSubtypes.All(subtype => SubtypeNames.Printed(subtype) == subtype.ToString()))
            {
                var noun = string.Join(' ', except.AddSubtypes.Select(SubtypeNames.Printed));
                typed = $"{wording.Subject}'s {SliceInfo.Article(noun)} {noun} in addition to {wording.Possessive} other "
                    + (wording.CreatureTypes ? "creature types" : "types");
            }
            if (typed is null || except.AddKeywords.Count > 1) return null;
            clauses.Add(typed);
            if (except.AddKeywords.Count > 0)
            {
                if (KeywordWords(except.AddKeywords[0]) is not { } keyword) return null;
                clauses.Add(wording?.ImplicitSubject == true && clauses.Count > 0 ? "has " + keyword : Has + keyword);
            }
        }
        else
        {
            if (except.AddTypes.Count > 0)
            {
                if (except.AddTypes is not [var type]) return null;
                var words = $"it's {(type is CardType.Artifact or CardType.Enchantment ? "an" : "a")} "
                    + $"{type.ToString().ToLowerInvariant()}{Addition}";
                if (!OneType().IsMatch(words)) return null;
                clauses.Add(words);
            }

            if (except.AddKeywords.Count > 0)
            {
                if (except.AddKeywords.Count > 1 && !except.AddKeywords.Any(KeywordTriggers.ReadsStandalone)) return null;
                var keywords = except.AddKeywords.Select(KeywordWords).ToArray();
                if (keywords.Any(keyword => keyword is null)) return null;
                var keyword = Join(keywords.Select(keyword => keyword!).ToArray());
                clauses.Add(wording?.ImplicitSubject == true && clauses.Count > 0 ? "has " + keyword : Has + keyword);
            }
        }

        if (except.SetColors is { } colors)
        {
            if (colors.Count == 0) clauses.Add("it's colorless");
            else if (colors is [var color]) clauses.Add("it's " + color.ToString().ToLowerInvariant());
            else return null;
        }
        if (except.KeepAbility) clauses.Add("it has this ability");
        foreach (var frame in except.AddAbilities)
        {
            if (WriteAbility(frame) is not { } words) return null;
            clauses.Add(words);
        }
        if (except.CountedSize is { } count)
        {
            if (except.AddKeywords.Count > 0 || except.RemoveSupertypes.Count > 0 && !first
                || CountedSizeWords(count) is not { } counted) return null;
            clauses.Add(counted);
        }
        if (except.RemoveSupertypes.Count > 0 && !first) clauses.Add(NotLegendary);
        if (wording?.ImplicitSubject == true && first && clauses.Count > 1 && clauses[1].StartsWith("it's ", StringComparison.Ordinal))
            clauses[1] = "is " + clauses[1]["it's ".Length..];

        return Join(clauses);
    }

    internal static string? Join(IReadOnlyList<string> clauses) => clauses.Count switch
    {
        0 => null,
        1 => clauses[0],
        2 => $"{clauses[0]} and {clauses[1]}",
        _ => $"{string.Join(", ", clauses.Take(clauses.Count - 1))}, and {clauses[^1]}",
    };

    internal static string? WithEntryRiders(string? characteristicWords, IReadOnlyList<string> riders) =>
        characteristicWords is null ? Join(riders) : Join([.. riders, characteristicWords]);

    private static string? TypedWords(CopyExceptionsDef except)
    {
        if (except.AddTypes.Count == 0 || except.AddSubtypes.Any(type => SubtypeNames.Printed(type) != type.ToString())) return null;
        var subtypes = string.Join(' ', except.AddSubtypes.Select(SubtypeNames.Printed));
        var types = string.Join(' ', except.AddTypes.Select(type => type.ToString().ToLowerInvariant()));
        var words = $"it's {SliceInfo.Article(subtypes)} {subtypes} {types}{Addition}";
        return Typed().IsMatch(words) ? words : null;
    }

    private static string? BodyWords(CopyExceptionsDef except)
    {
        if (except.PowerToughness is not var (power, toughness) || except.AddTypes.Count == 0 || except.AddSubtypes.Count == 0
            || except.AddKeywords.Count > 1) return null;
        var with = "";
        if (except.AddKeywords.Count == 1)
        {
            if (KeywordWords(except.AddKeywords[0]) is not { } keyword) return null;
            with = $" with {keyword}";
        }

        var article = power is 8 or 11 or 18 or (>= 80 and <= 89) ? "an" : "a";
        var subtypes = string.Join(' ', except.AddSubtypes.Select(SubtypeNames.Printed));
        var types = string.Join(' ', except.AddTypes.Select(type => type.ToString().ToLowerInvariant()));
        var words = string.Create(CultureInfo.InvariantCulture,
            $"it's {article} {power}/{toughness} {subtypes} {types}{with}{Addition}");
        // Only words the reader takes back are written: another card type, a size it does not read or a subtype printed as
        // more than one plain word ("Time Lord", "Assembly-Worker") has none here.
        return except.AddSubtypes.All(type => SubtypeNames.Printed(type) == type.ToString()) && Body().IsMatch(words)
            ? words : null;
    }

    // Accept a marker that works on its own or a complete unnumbered keyword trigger.
    internal static string? KeywordWords(string printed)
    {
        var keyword = SliceInfo.Lower(printed);
        return KeywordTriggers.ReadsStandalone(printed) || printed == Changeling.Keyword
            || GrantedKeywordFamily.IsPlain(keyword) && SliceInfo.Sentence(keyword) == printed && GrantedAbility.WorksFromItsMarker(printed)
            ? keyword : null;
    }
}
