using System.Globalization;
using System.Text.RegularExpressions;
using Majik.Core.Abilities;
using Majik.Core.CardText.Families;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;

namespace Majik.Core.CardText;

/// <summary>
/// CR 707.9 — the one reader and writer of the words after "except" in a copy instruction, without the final period.
/// It knows these clauses, joined as a printed list: "its name is [the card's own name]", "it's legendary in addition to
/// its other types", "it's a N/N [subtypes] [card types] (with [keyword]) in addition to its other types", "it's a[n]
/// [card type] in addition to its other types", "it has [keyword]" and "it isn't legendary" (CR 707.9a, 707.9b). "The
/// token" is read as "it" where it is the subject of the last two. The quoted ability may define both stats by a count
/// (CR 604.3). Other quoted abilities, "this ability", colours and counters refuse the whole phrase.
/// </summary>
internal static partial class CopyExceptionPhrase
{
    private const string NameIs = "its name is ";
    private const string Legendary = "it's legendary in addition to its other types";
    private const string Addition = " in addition to its other types";
    private const string NotLegendary = "it isn't legendary";
    private const string Has = "it has ";
    private const string CountedSize = "it has \"This creature's power and toughness are each equal to the number of ";
    [GeneratedRegex(@"\A(?<subject>it|he|she)'s a legendary (?<subtype>.+) in addition to (?<owner>its|his|her) other types\z",
        RegexOptions.CultureInvariant)]
    private static partial Regex LegendarySubtypeClause();

    internal static CardSubtype? ReadLegendarySubtype(string clause)
    {
        if (LegendarySubtypeClause().Match(clause) is not { Success: true } match) return null;
        var subject = match.Groups["subject"].Value;
        var wording = new CopyExceptionWording(His: subject == "he", Her: subject == "she");
        var printed = match.Groups["subtype"].Value;
        return match.Groups["owner"].Value == wording.Possessive
            && SubtypeNames.TryParse(printed, out var subtype) && SubtypeNames.Printed(subtype) == printed
            && CreatureTypes.IsCreatureType(subtype) ? subtype : null;
    }

    private const string EndQuote = ".\"";

    internal static Quantity? ReadCountedSize(string clause) =>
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

    [GeneratedRegex(@"\Ait has (?<keyword>[a-z]+(?: strike)?)(?=\z| and |, )", RegexOptions.CultureInvariant)]
    private static partial Regex HasKeyword();

    [GeneratedRegex(@"\Ait's an? (?<power>0|[1-9][0-9]?)/(?<toughness>0|[1-9][0-9]?) (?<subtypes>(?:[A-Z][a-z]+ )+)"
        + "(?<types>(?:(?:artifact|creature|enchantment|land) )*(?:artifact|creature|enchantment|land))"
        + @"(?: with (?<keyword>[a-z]+(?: strike)?))?" + Addition + @"\z", RegexOptions.CultureInvariant)]
    private static partial Regex Body();

    /// <summary>The exceptions <paramref name="words"/> state on the card <paramref name="ownName"/>, or null.</summary>
    internal static CopyExceptionsDef? Read(string words, string ownName, CopyExceptionWording? wording = null)
    {
        var rest = Canonical(words);
        var name = ownName.Length > 0 && Take(ref rest, $"{wording?.Possessive ?? "its"} name is {ownName}") ? ownName : null;
        if (name is not null && ReadLegendarySubtype(rest) is { } added)
        {
            var special = new CopyExceptionsDef(name, AddSubtypes: Seq.Of(added),
                AddSupertypes: Seq.Of(CardSupertype.Legendary));
            return Write(special, ownName, wording) == words ? special : null;
        }
        var legendary = Take(ref rest, Legendary);
        (int, int)? size = null;
        Seq<CardType> types = default;
        Seq<CardSubtype> subtypes = default;
        Seq<string> keywords = default;
        var first = wording?.NotLegendaryFirst == true && Take(ref rest, NotLegendary);
        if (Body().Match(rest) is { Success: true } body)
        {
            var named = body.Groups["subtypes"].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var known = new List<CardSubtype>(named.Length);
            foreach (var word in named)
            {
                if (!SubtypeNames.TryParse(word, out var subtype)) return null;
                known.Add(subtype);
            }

            subtypes = new(known);
            types = new(body.Groups["types"].Value.Split(' ').Select(word => Enum.Parse<CardType>(word, ignoreCase: true)));
            size = (int.Parse(body.Groups["power"].Value, CultureInfo.InvariantCulture),
                int.Parse(body.Groups["toughness"].Value, CultureInfo.InvariantCulture));
            if (body.Groups["keyword"] is { Success: true } keyword) keywords = Seq.Of(SliceInfo.Sentence(keyword.Value));
        }

        if (size is null && Typed().Match(rest) is { Success: true } typed)
        {
            var known = new List<CardSubtype>();
            foreach (var word in typed.Groups["subtypes"].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                if (!SubtypeNames.TryParse(word, out var subtype)) return null;
                known.Add(subtype);
            }

            subtypes = new(known);
            types = new(typed.Groups["types"].Value.Split(' ').Select(word => Enum.Parse<CardType>(word, ignoreCase: true)));
            Take(ref rest, typed.Value);
        }

        if (size is null && types.Count == 0 && OneType().Match(rest) is { Success: true } one)
        {
            types = Seq.Of(Enum.Parse<CardType>(one.Groups["type"].Value, ignoreCase: true));
            Take(ref rest, one.Value);
        }

        if (size is null && HasKeyword().Match(rest) is { Success: true } has)
        {
            keywords = Seq.Of(SliceInfo.Sentence(has.Groups["keyword"].Value));
            Take(ref rest, has.Value);
        }

        var counted = size is null && keywords.Count == 0 ? ReadCountedSize(rest) : null;
        var ordinary = first || Take(ref rest, NotLegendary);
        if (name is null && !legendary && !ordinary && size is null && counted is null
            && types.Count == 0 && keywords.Count == 0) return null;
        var read = new CopyExceptionsDef(name, size, types, subtypes,
            legendary ? Seq.Of(CardSupertype.Legendary) : default,
            ordinary ? Seq.Of(CardSupertype.Legendary) : default, keywords, counted);
        // Every word is consumed exactly when writing what was read gives the words back.
        return Write(read, ownName, wording) == Canonical(words) ? read : null;
    }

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
                    AddTypes.Count: 0, RemoveSupertypes.Count: 0, AddKeywords.Count: 0,
                    AddSubtypes: [var subtype], AddSupertypes: [CardSupertype.Legendary] }
            && CreatureTypes.IsCreatureType(subtype))
        {
            if (wording is { Her: true, His: true } or { NotLegendaryFirst: true }) return null;
            var possessive = wording?.Possessive ?? "its";
            var subject = wording?.Subject ?? "it";
            return $"{possessive} name is {ownName} and {subject}'s a legendary {SubtypeNames.Printed(subtype)} in addition to {possessive} other types";
        }
        if (wording?.Her == true) return null;

        var clauses = new List<string>(3);
        var sized = except.PowerToughness is not null;
        var first = wording?.NotLegendaryFirst == true;
        if (first && except.RemoveSupertypes.Count == 0) return null;
        // A wording that says nothing here is no wording of these exceptions.
        if (wording is { His: true } && except.Name is null) return null;
        if (first) clauses.Add(NotLegendary);
        if (except.Name is not null) clauses.Add($"{wording?.Possessive ?? "its"} name is {except.Name}");
        if (except.AddSupertypes.Count > 0) clauses.Add(Legendary);
        if (sized)
        {
            if (BodyWords(except) is not { } body) return null;
            clauses.Add(body);
        }
        else if (except.AddSubtypes.Count > 0)
        {
            if (TypedWords(except) is not { } typed || except.AddKeywords.Count > 1) return null;
            clauses.Add(typed);
            if (except.AddKeywords.Count > 0)
            {
                if (KeywordWords(except.AddKeywords[0]) is not { } keyword) return null;
                clauses.Add(Has + keyword);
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
                if (except.AddKeywords is not [var added] || KeywordWords(added) is not { } keyword) return null;
                clauses.Add(Has + keyword);
            }
        }

        if (except.CountedSize is { } count)
        {
            if (except.AddKeywords.Count > 0 || except.RemoveSupertypes.Count > 0 && !first
                || CountedSizeWords(count) is not { } counted) return null;
            clauses.Add(counted);
        }
        if (except.RemoveSupertypes.Count > 0 && !first) clauses.Add(NotLegendary);

        return clauses.Count switch
        {
            0 => null,
            1 => clauses[0],
            2 => $"{clauses[0]} and {clauses[1]}",
            3 => $"{clauses[0]}, {clauses[1]}, and {clauses[2]}",
            _ => null,
        };
    }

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

    // The copy gets the keyword marker alone, so only a keyword that works from its marker is one it can be given.
    private static string? KeywordWords(string printed)
    {
        var keyword = SliceInfo.Lower(printed);
        return GrantedKeywordFamily.IsPlain(keyword) && SliceInfo.Sentence(keyword) == printed
            && GrantedAbility.WorksFromItsMarker(printed) ? keyword : null;
    }

    // The clause at the start of what is left, with the list punctuation after it.
    private static bool Take(ref string rest, string clause)
    {
        if (!rest.StartsWith(clause, StringComparison.Ordinal)) return false;
        rest = rest[clause.Length..];
        foreach (var separator in (ReadOnlySpan<string>)[", and ", " and ", ", "])
        {
            if (!rest.StartsWith(separator, StringComparison.Ordinal)) continue;
            rest = rest[separator.Length..];
            break;
        }

        return true;
    }
}
