using System.Text;
using System.Text.RegularExpressions;
using Majik.Core.CardData;
using Majik.Core.Cards.Types;

namespace Majik.Core.CardText;

/// <summary>
/// How a printed line names its own card (line-shape proof design 2.1, "Row"): the card's name, a legendary card's shortened
/// name (CR 201.5c), or "this &lt;one of its own types or subtypes&gt;" (CR 201.5). The catalog uses <see cref="Mark"/> to group equivalent self-references. The grammar
/// keeps the validated spelling on each leaf for the printed round trip.
/// </summary>
public static class SelfReference
{
    /// <summary>The catalog marker for the card itself.</summary>
    public const string Mark = "~";

    private static readonly Regex TypeWord = new(@"[A-Za-z]+", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex NameContinuation = new(@"^ (?:(?:the|of) )?\p{Lu}", RegexOptions.CultureInvariant);
    private static readonly Regex TypeModifier = new(
        @"\b(?:a|an|another|each|all|every|any|other|target) $", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
    private static readonly Regex TypeNoun = new(
        @"^ (?:artifacts?|battles?|cards?|creatures?|enchantments?|lands?|permanents?|planeswalkers?|spells?|tokens?)\b",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
    private static readonly Regex AbilityWord = new(@"^[^{}:.,\r\n""—]+ — ", RegexOptions.CultureInvariant);

    /// <summary>Mark the name tokens that refer to this source (CR 201.5c).
    /// An explicit name choice, a type phrase and an ability word keep their spelling.</summary>
    public static string Normalise(string line, CardEntity card)
    {
        ArgumentNullException.ThrowIfNull(card);
        if (LineReadingCache.Current is not { } cache) return MarkReferences(line, card);
        if (cache.Marked.TryGetValue((card, line), out var marked)) return marked;
        return cache.Marked[(card, line)] = MarkReferences(line, card);
    }

    private static string MarkReferences(string line, CardEntity card)
    {
        var text = MarkNames(line, card, Mark);
        if (!text.Contains("this ", StringComparison.OrdinalIgnoreCase)) return text;
        return MarkThis(text, NounsOf(card));
    }

    // "this <noun>" with a word boundary at each end, the first noun that fits, as a pattern of alternatives would take it.
    // A pattern made of one card's nouns is parsed again for each card the process has not just seen.
    private static string MarkThis(string text, string[] nouns)
    {
        StringBuilder? marked = null;
        var end = 0;
        for (var start = 0; start + 5 <= text.Length; start++)
        {
            if (text[start] is not ('t' or 'T') || !text.AsSpan(start + 1).StartsWith("his ", StringComparison.Ordinal)
                || start > 0 && IsWordCharacter(text[start - 1])) continue;
            foreach (var noun in nouns)
            {
                var after = start + 5 + noun.Length;
                if (!text.AsSpan(start + 5).StartsWith(noun, StringComparison.Ordinal)
                    || after < text.Length && IsWordCharacter(text[after])) continue;
                marked ??= new StringBuilder(text.Length);
                marked.Append(text, end, start - end).Append(Mark);
                end = after;
                start = after - 1;
                break;
            }
        }

        return marked?.Append(text, end, text.Length - end).ToString() ?? text;
    }

    // What \b takes for a word character: a letter, a digit, a mark, a connector or a zero-width joiner.
    internal static bool IsWordCharacter(char c) =>
        char.IsLetterOrDigit(c) || c is '\u200c' or '\u200d' || char.GetUnicodeCategory(c)
            is System.Globalization.UnicodeCategory.NonSpacingMark or System.Globalization.UnicodeCategory.ConnectorPunctuation;

    private static string[] NounsOf(CardEntity card)
    {
        if (LineReadingCache.Current is not { } cache) return [.. Nouns(card)];
        if (cache.Nouns.TryGetValue(card, out var held)) return held;
        return cache.Nouns[card] = [.. Nouns(card)];
    }

    private static (string Name, bool Shortened)[] NamesOf(CardEntity card)
    {
        if (LineReadingCache.Current is not { } cache) return [.. Names(card).OrderByDescending(n => n.Name.Length)];
        if (cache.Names.TryGetValue(card, out var held)) return held;
        return cache.Names[card] = [.. Names(card).OrderByDescending(n => n.Name.Length)];
    }

    /// <summary>Mark with <paramref name="mark"/> only the references by the card's full or short name (CR 201.5c), not
    /// "this creature". In a quoted ability the name is the granter and "this creature" the bearer (CR 201.5a).</summary>
    internal static string MarkNames(string line, CardEntity card, string mark) => MarkNames(line, card, mark, null);

    // A new printing retains the distinction between each full and shortened name.
    internal static string MarkNames(string line, CardEntity card, Func<string, bool, string> replace) =>
        MarkNames(line, card, Mark, replace);

    private static string MarkNames(string line, CardEntity card, string mark, Func<string, bool, string>? replace)
    {
        var references = NamesOf(card);
        StringBuilder? marked = null;
        var end = 0;
        for (var start = 0; start < line.Length; start++)
        {
            if (start > 0 && IsNameCharacter(line[start - 1])) continue;
            foreach (var (name, shortened) in references)
            {
                if (!line.AsSpan(start).StartsWith(name, StringComparison.Ordinal)) continue;
                var after = start + name.Length;
                if (after < line.Length && IsNameCharacter(line[after])) continue;
                if (IsSourceRole(line, start, after, name, shortened))
                {
                    marked ??= new StringBuilder(line.Length);
                    marked.Append(line, end, start - end).Append(replace is null ? mark : replace(name, shortened));
                    end = after;
                }

                // A complete name takes precedence over its short form, even in another role.
                start = after - 1;
                break;
            }
        }

        return marked?.Append(line, end, line.Length - end).ToString() ?? line;
    }

    private static bool IsNameCharacter(char c) => char.IsLetterOrDigit(c);

    private static bool IsSourceRole(string text, int start, int end, string name, bool shortened)
    {
        var before = text.AsSpan(0, start);
        var after = text.AsSpan(end);
        if (before.EndsWith("named ", StringComparison.OrdinalIgnoreCase)) return false;
        if (shortened && NameContinuation.IsMatch(after)) return false;
        if (IsATypeWord(name) && (TypeModifier.IsMatch(before) || TypeNoun.IsMatch(after))) return false;
        // CR 701.1: a name can also be a keyword action. A paragraph that opens with it and names a target next is the
        // instruction ("Regenerate target creature."): after its own name a card needs a verb before the target.
        if ((before.IsEmpty || before[^1] == '\n') && after.StartsWith(" target ", StringComparison.Ordinal)) return false;

        // CR 207.2c: an ability word labels the paragraph; it is outside the ability's
        // instruction, even when the label includes the source's name.
        var lineStart = before.LastIndexOf('\n') + 1;
        foreach (var label in AbilityWord.EnumerateMatches(text.AsSpan(lineStart)))
            if (start < lineStart + label.Length) return false;
        return true;
    }

    /// <summary>Recognise only a complete reference to this card (CR 201.5, 700.7).</summary>
    public static bool IsWholeReference(string words, CardEntity? card) =>
        words == Mark || (card is not null && Normalise(words, card) == Mark);

    private static IEnumerable<(string Name, bool Shortened)> Names(CardEntity card)
    {
        var typeLine = card.TypeLine ?? string.Empty;
        var types = typeLine.Split(" // ");
        // Every name the card has, each with the type line of its own face where the row says which that is.
        var faces = new[] { (Name: card.Name, TypeLine: typeLine) }
            .Concat(card.Name.Split(" // ").Select((name, i) => (Name: name, TypeLine: i < types.Length ? types[i] : typeLine)))
            .Concat(card.Faces.Select(f => (Name: f.Name, TypeLine: f.TypeLine ?? string.Empty)));
        return faces.SelectMany(face => ShortForms(face.Name, face.TypeLine)).Where(n => n.Name.Length > 0).Distinct();
    }

    private static readonly string[] Titles = [" the ", " of "];

    /// <summary>
    /// A legendary card's text may use a shortened version of its name (CR 201.5c): the part before the comma ("Akroma" for
    /// "Akroma, Angel of Fury"), or, for a legendary creature or planeswalker with no comma, the part before its title ("Crovax"
    /// for "Crovax the Cursed", "Veldrane" for "Veldrane of Sengir"). A name that is also a subtype is read according to its role
    /// (CR 205.3). A first name with no title after it ("Zurgo Helmsmasher") is not read:
    /// nothing in the name tells it from a rank or a type. A rank and surname can omit the intervening given name.
    /// </summary>
    internal static IEnumerable<(string Name, bool Shortened)> ShortForms(string name, string typeLine)
    {
        yield return (name, false);
        var comma = name.IndexOf(", ", StringComparison.Ordinal);
        var personalName = comma > 0 ? name[..comma] : name;
        if (comma > 0) yield return (personalName, true);

        var types = LineText.BeforeDash(typeLine);
        if (!types.Contains("Legendary", StringComparison.Ordinal)
            || !types.Contains("Creature", StringComparison.Ordinal) && !types.Contains("Planeswalker", StringComparison.Ordinal)) yield break;
        // The subtitle after a comma is already handled; only inspect the words of the personal name.
        var title = Titles.Select(t => personalName.IndexOf(t, StringComparison.Ordinal)).Where(i => i > 0).DefaultIfEmpty(-1).Min();
        if (title < 0)
        {
            // CR 201.5c. Some cards use their rank and surname together, omitting their given name.
            var parts = personalName.Split(' ');
            if (parts.Length >= 3 && parts.All(part => part.Length > 0 && char.IsUpper(part[0])))
                yield return ($"{parts[0]} {parts[^1]}", true);
            yield break;
        }
        if (comma > 0) yield break;
        var given = personalName[..title];
        // "Shang-Chi and the Ten Rings": what stands before "the" is not a name that ends there.
        if (given is "The" or "A" or "An" || given.EndsWith(" and", StringComparison.Ordinal)) yield break;
        yield return (given, true);
    }

    private static bool IsATypeWord(string word) =>
        Enum.TryParse<CardSubtype>(word, out _) || Enum.TryParse<CardType>(word, out _) || Enum.TryParse<CardSupertype>(word, out _);

    private static IEnumerable<string> Nouns(CardEntity card)
    {
        var typeLines = new[] { card.TypeLine }.Concat(card.Faces.Select(f => f.TypeLine));
        foreach (var word in typeLines.SelectMany(t => TypeWord.Matches(t ?? string.Empty)).Select(m => m.Value).Distinct())
        {
            if (word is "Legendary" or "Basic" or "Snow" or "World" or "Tribal") continue;
            yield return word;
            if (char.IsUpper(word[0]) && word.Length > 1) yield return char.ToLowerInvariant(word[0]) + word[1..];
        }
        yield return "permanent";
    }
}
