using System.Globalization;
using System.Text.RegularExpressions;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards.Types;

namespace Majik.Core.Api.Tests.GeneratedDefinitions;

/// <summary>Changes one value in a printed ability, keeping its grammar and any linked references to that value.</summary>
internal static class CardReadingVariants
{
    internal sealed record Slot(string Kind, string Value, IEnumerable<string> Alternatives);

    private static readonly string[] Counts = ["one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten"];
    private static readonly string[] Colors = ["white", "blue", "black", "red", "green"];
    private static readonly CardSubtype[] CreatureTypes = [.. SubtypeClasses.Creatures.OrderBy(SubtypeNames.Printed, StringComparer.Ordinal)];

    private static readonly Regex Numbers = new(
        @"(?<stats>[+-]?\d+/[+-]?\d+)(?<counter> counters?\b)?|\b(?<number>\d+)\b|\b(?<count>(?i:one|two|three|four|five|six|seven|eight|nine|ten))\b",
        RegexOptions.CultureInvariant);
    private static readonly Regex Discover = new(@"\b[Dd]iscover (?<amount>\d+)\..*?mana value is less than (?<limit>\k<amount>)\b",
        RegexOptions.CultureInvariant);
    private static readonly Regex Choice = new(@"\b[Cc]hoose (?<count>one|two|three|four|five)\b", RegexOptions.CultureInvariant);
    private static readonly Regex Color = new(@"\b(white|blue|black|red|green)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex TypeWord = new(@"\b\p{Lu}[\p{L}-]*(?: (?:Worker|Lord))?\b", RegexOptions.CultureInvariant);

    internal static IEnumerable<Slot> In(PrintedLine line, int part)
    {
        var text = line.Parts[part].Text;
        // Ability words and entry-choice labels do not describe the effect (CR 207.2c, 607.2m).
        var dash = text.IndexOf(" — ", StringComparison.Ordinal);
        var start = line.IsAnchoredChoice && part == 0 ? text.Length : dash < 0 || text[..dash].Contains('}') ? 0 : dash + 3;
        if (line.Parts[part].Section.Kind == SectionKind.ClassLevel && LineSplitter.LevelBarCost(text) is not null)
            yield break; // A level bar's level must agree with its place (CR 717.2).

        var discover = Discover.Match(text, start);
        var choose = part == 0 && line.IsModal ? Choice.Match(text, start) : Match.Empty;
        foreach (Match match in Numbers.Matches(text, start))
        {
            if (match.Groups["counter"].Success) continue; // +1/+1 and -1/-1 are counter names (CR 122.1a).
            if (match.Groups["stats"] is { Success: true } stats)
            {
                yield return new("number", stats.Value, Stats(text, stats));
                continue;
            }
            var number = match.Groups["number"];
            if (number.Success)
            {
                if (discover.Success && number.Index == discover.Groups["limit"].Index) continue;
                if (number.Index == 0 && text.AsSpan(number.Length).StartsWith("+ |", StringComparison.Ordinal)) continue;
                if (number.Index == 8 && text.StartsWith("STATION ", StringComparison.Ordinal)) continue;
                yield return new("number", number.Value, Digits(text, number, discover));
                continue;
            }
            var count = match.Groups["count"];
            var after = text.AsSpan(count.Index + count.Length);
            if (choose.Success && count.Index == choose.Groups["count"].Index)
            {
                // The remaining modes must still be legal choices (CR 700.2).
                if (!after.StartsWith(" —", StringComparison.Ordinal)) continue;
                var maximum = line.Parts.Count - 1;
                yield return new("number", count.Value.ToLowerInvariant(), CountWords(text, count, Counts.Take(maximum)));
            }
            else if (!count.Value.Equals("one", StringComparison.OrdinalIgnoreCase) || after.StartsWith(" mana", StringComparison.Ordinal))
            {
                if (after.StartsWith(" another", StringComparison.Ordinal) || after.StartsWith(" of ", StringComparison.Ordinal)
                    || after.StartsWith(" and ", StringComparison.Ordinal)
                    || after.StartsWith(" or ", StringComparison.Ordinal)
                        && !after.StartsWith(" or more", StringComparison.Ordinal)
                        && !after.StartsWith(" or fewer", StringComparison.Ordinal)
                        && !after.StartsWith(" or less", StringComparison.Ordinal)) continue;
                // Two and higher use the same plural, and mana is uncountable even after "one".
                yield return new("number", count.Value.ToLowerInvariant(), CountWords(text, count, Counts.Skip(1)));
            }
        }

        var colors = Color.Matches(text, start);
        foreach (Match color in colors)
            yield return new("color", color.Value.ToLowerInvariant(), Colors.Where(other =>
                    !colors.Any(match => match.Value.Equals(other, StringComparison.OrdinalIgnoreCase)))
                .Select(other => Replace(text, color, MatchInitialCase(color.Value, other))));

        var types = TypeWord.Matches(text, start).Select(match => (Match: match, Type: CreatureType(match.Value)))
            .Where(term => term.Type is not null && !text.AsSpan(0, term.Match.Index).EndsWith("named ", StringComparison.Ordinal)).ToArray();
        foreach (var group in types.GroupBy(term => term.Type!.Value))
        {
            var existing = group.Key;
            var candidates = CreatureTypes.Where(type => type != existing && types.All(term => term.Type != type));
            yield return new("creature type", SubtypeNames.Printed(existing), CreatureAlternatives(text, [.. group.Select(term => term.Match)],
                existing, candidates));
        }
    }

    private static CardSubtype? CreatureType(string word)
    {
        if (SubtypeNames.TryParse(word, out var type) && SubtypeClasses.Creatures.Contains(type)) return type;
        return AffectedGroupFamily.SubtypeByPlural(word) is { } plural && SubtypeClasses.Creatures.Contains(plural) ? plural : null;
    }

    private static IEnumerable<string> CreatureAlternatives(string text, Match[] occurrences, CardSubtype existing,
        IEnumerable<CardSubtype> candidates)
    {
        foreach (var type in candidates)
        {
            var changed = text;
            foreach (var occurrence in occurrences.Reverse())
            {
                var singular = occurrence.Value == SubtypeNames.Printed(existing);
                var word = singular ? SubtypeNames.Printed(type) : AffectedGroupFamily.Plural(type);
                changed = Replace(changed, occurrence, word);
                if (!singular) continue;
                var before = text.AsSpan(0, occurrence.Index);
                var article = LineText.Article(word) + " ";
                if (before.EndsWith(" an ", StringComparison.Ordinal)) changed = changed[..(occurrence.Index - 3)] + article + changed[occurrence.Index..];
                else if (before.EndsWith(" a ", StringComparison.Ordinal)) changed = changed[..(occurrence.Index - 2)] + article + changed[occurrence.Index..];
            }
            yield return changed;
        }
    }

    private static IEnumerable<string> CountWords(string text, Group match, IEnumerable<string> candidates) =>
        candidates.Where(word => !word.Equals(match.Value, StringComparison.OrdinalIgnoreCase))
            .Select(word => Replace(text, match, MatchInitialCase(match.Value, word)));

    private static string MatchInitialCase(string original, string word) =>
        char.IsUpper(original[0]) ? char.ToUpperInvariant(word[0]) + word[1..] : word;

    private static IEnumerable<string> Digits(string text, Group match, Match discover)
    {
        var after = text.AsSpan(match.Index + match.Length);
        var before = text.AsSpan(0, match.Index);
        // A numeric label and the second endpoint of ranges do not provide an independent amount.
        if (after.StartsWith("–", StringComparison.Ordinal) || before.EndsWith("–", StringComparison.Ordinal)) yield break;
        if (!int.TryParse(match.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var value)) yield break;
        foreach (var other in NumbersNear(value))
        {
            var replacement = other.ToString(CultureInfo.InvariantCulture);
            var changed = discover.Success && match.Index == discover.Groups["amount"].Index
                ? Replace(text, discover.Groups["limit"], replacement) : text;
            yield return Replace(changed, match, replacement);
        }
    }

    private static IEnumerable<string> Stats(string text, Group match)
    {
        var pair = match.Value.Split('/');
        var power = int.Parse(pair[0], CultureInfo.InvariantCulture);
        var toughness = int.Parse(pair[1], CultureInfo.InvariantCulture);
        foreach (var (p, t) in new[] { (power + 1, toughness + 1), (power + 2, toughness), (power, toughness + 2) })
            yield return Replace(text, match, $"{Signed(p, pair[0])}/{Signed(t, pair[1])}");
    }

    private static string Signed(int value, string original) =>
        value.ToString(original.StartsWith('+') ? "+0;-0;+0" : "0;-0;0", CultureInfo.InvariantCulture);

    private static IEnumerable<int> NumbersNear(int value) => new[] { value + 1, value - 1, 2, 3, 4, 5, 6, 8, 10 }
        .Where(other => other > 0 && other != value).Distinct();

    private static string Replace(string text, Group span, string value) => text[..span.Index] + value + text[(span.Index + span.Length)..];
}
