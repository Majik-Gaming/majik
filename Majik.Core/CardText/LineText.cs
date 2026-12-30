using System.Text.RegularExpressions;
using Majik.Core.CardData;

namespace Majik.Core.CardText;

/// <summary>What the whole-line families share when they read a line: the line without reminder text, the
/// kinds of card a line is read on, and the printed forms of numbers, articles and mana.</summary>
public static class LineText
{
    private static readonly Regex Reminder = new(@"\s*\([^()]*\)", RegexOptions.CultureInvariant);

    private static readonly string[] NumberWords = ["zero", "one", "two", "three", "four", "five"];

    /// <summary>The line without its reminder text, which is not rules text (CR 207.2).</summary>
    public static string Bare(string text)
    {
        if (LineReadingCache.Current is not { } cache) return WithoutReminder(text);
        if (cache.Bare.TryGetValue(text, out var bare)) return bare;
        return cache.Bare[text] = WithoutReminder(text);
    }

    internal const string Battlefront = "Battlefront";
    internal const string BattlefrontPrefix = Battlefront + " — ";

    // CR 207.2c: the ability word belongs to the printing, not to the ability's rules.
    internal static string WithoutBattlefront(string text, out bool battlefront)
    {
        battlefront = text.StartsWith(BattlefrontPrefix, StringComparison.Ordinal);
        return battlefront ? text[BattlefrontPrefix.Length..] : text;
    }

    private static string WithoutReminder(string text) =>
        (text.Contains('(') ? Reminder.Replace(text, "") : text).Trim();

    internal static bool IsUnconditional(PrintedLine line) =>
        line is { Number: > 0, Section.Kind: SectionKind.None, IsGrouped: false, Context: PrintedParagraphContext.None };

    internal static bool IsUnderStationSymbol(PrintedLine line) =>
        line is { Number: > 0, Section.Kind: SectionKind.None, IsGrouped: false, Context: PrintedParagraphContext.Station };

    // The one line under a station symbol with these words; two with the same words hold two symbols' abilities.
    internal static PrintedLine? UnderStationSymbol(CardEntity card, string text)
    {
        PrintedLine? match = null;
        foreach (var line in PrintedLines.Of(card))
        {
            if (!IsUnderStationSymbol(line) || line.RecordText != text) continue;
            if (match is not null) return null;
            match = line;
        }
        return match;
    }

    /// <summary>Whether the card can be a creature on the battlefield: it is one, its crew line makes it one (CR
    /// 702.122a), or a station symbol does (CR 722.2b). A family that reads what only a creature does asks this.</summary>
    public static bool CanBeCreature(CardEntity card) =>
        BeforeDash(card.TypeLine).Contains("Creature", StringComparison.Ordinal) || CrewFamily.Crews(card)
        || StationSections.Of(card, out _) is { CreatureAt: not null };

    // CR 715.2: a chapter is an ability of the Saga; its own section is all that sets it apart.
    internal static bool IsChapter(PrintedLine line) =>
        line is { Number: > 0, Section.Kind: SectionKind.Chapter, IsGrouped: false, Context: PrintedParagraphContext.None };

    // CR 700.2: all parts of the modal paragraph belong to the same, unscoped ability.
    // A quotation inside a mode is part of that mode's instruction ("... creature token with \"...\""), and the mode is
    // read whole, quotation and all.
    internal static bool IsUnconditionalModal(PrintedLine line) =>
        line is { IsModal: true, Number: > 0, Section.Kind: SectionKind.None }
        && line.Parts.All(part => part.Context == PrintedParagraphContext.None);

    internal static bool IsUnconditionalAnchoredChoice(PrintedLine line) =>
        line.IsAnchoredChoice && IsUnconditionalGroup(line);

    private static bool IsUnconditionalGroup(PrintedLine line) =>
        line is { Number: > 0, Section.Kind: SectionKind.None } && line.Parts.All(part => part is
        {
            Context: PrintedParagraphContext.None, UnquotedText: null, Quotations.Count: 0,
        });

    // A short self-reference must resolve only within the face the paragraph is on (CR 201.5, 712.6).
    internal static CardEntity? FaceEntity(CardEntity card, string? name)
    {
        if (name is null) return card.Faces.Count == 0 && HasOneFace(card) ? card : null;
        return card.Faces.Where(face => face.Name == name).Take(2).ToArray() is [var face]
            ? new CardEntity { Name = face.Name, TypeLine = face.TypeLine ?? "" }
            : null;
    }

    // CR 709.3, 716.2b, 721.2b. One face as a card with only its own characteristics.
    internal static CardEntity IndividualFace(CardEntityFace face) => new()
    {
        Name = face.Name,
        ManaCost = face.ManaCost,
        TypeLine = face.TypeLine ?? "",
        OracleText = face.OracleText,
        Power = face.Power,
        Toughness = face.Toughness,
        Loyalty = face.Loyalty,
        PrintedColorsJson = face.Colors is null ? null : System.Text.Json.JsonSerializer.Serialize(face.Colors),
        ColorIndicator = face.ColorIndicator,
        Defense = face.Defense,
        Layout = "normal",
    };

    /// <summary>The face of an adventurer card a printed line is on, and that line as the face's own; null for a line
    /// of any other card.</summary>
    internal static (CardEntity Face, PrintedLine Line)? AdventurerLine(CardEntity card, PrintedLine line) =>
        card.Layout == "adventure" && line.Face is { } name ? AdventurerLine(card, line, name) : null;

    // Apart from the check above, whose answer for every other card then allocates nothing for the captured name.
    private static (CardEntity Face, PrintedLine Line)? AdventurerLine(CardEntity card, PrintedLine line, string name)
    {
        if (card.Faces.Where(face => face.Name == name).Take(2).ToArray() is not [var printed]) return null;
        var face = IndividualFace(printed);
        var first = PrintedLines.Of(card).First(other => other.Face == name).Number;
        return (face, PrintedLines.Of(face)[line.Number - first + 1]);
    }

    // Require the complete record text and a single scope. Repeated identical unrestricted
    // occurrences can share a reading, while a detached section body makes a text-only lookup ambiguous.
    internal static PrintedLine? UnconditionalParagraph(CardEntity card, string text,
        bool includeModal = false, bool includeAnchored = false, bool includeChapters = false) =>
        UnconditionalParagraph(PrintedLines.Of(card), text, includeModal, includeAnchored, includeChapters);

    internal static PrintedLine? UnconditionalParagraph(
        IReadOnlyList<PrintedLine> lines, string text, bool includeModal = false, bool includeAnchored = false,
        bool includeChapters = false)
    {
        PrintedLine? match = null;
        foreach (var line in lines)
        {
            if (line.Number == 0) continue;
            var exact = line.RecordText == text;
            if (!IsUnconditional(line) && !(exact && (includeModal && IsUnconditionalModal(line)
                || includeAnchored && IsUnconditionalAnchoredChoice(line) || includeChapters && IsChapter(line))))
            {
                if (exact || HasScopedBody(line, text)) return null;
                continue;
            }
            if (!exact && line.Parts[0].Quotations.Count != 0 && HasBody(line, text, includeScoped: false)) return null;
            if (!exact) continue;
            if (match is not null && line.Face != match.Face) return null;
            match = line;
        }
        return match;
    }

    private static bool HasScopedBody(PrintedLine line, ReadOnlySpan<char> text) =>
        HasBody(line, text, includeScoped: true);

    private static bool HasBody(PrintedLine line, ReadOnlySpan<char> text, bool includeScoped)
    {
        if (line.Face is { } face)
        {
            if (!text.StartsWith(face, StringComparison.Ordinal) || !text[face.Length..].StartsWith(": ", StringComparison.Ordinal))
                return false;
            text = text[(face.Length + 2)..];
        }

        foreach (var part in line.Parts)
        {
            if (includeScoped && ScopedBody(part).SequenceEqual(text)) return true;
            foreach (var quotation in part.Quotations)
                if (quotation.AsSpan().SequenceEqual(text)) return true;
        }
        return false;
    }

    private static ReadOnlySpan<char> ScopedBody(LinePart part)
    {
        var body = part.Text.AsSpan();
        if (part.QuotedPrefixLength > 0) body = body[..(part.QuotedPrefixLength - 1)].TrimEnd();
        if (part.Section.Kind is SectionKind.Mode or SectionKind.Anchor) body = body.TrimStart('•').TrimStart();

        var thresholdHeader = (part.Context & (PrintedParagraphContext.Station | PrintedParagraphContext.NumericThreshold)) != 0
            && LineSplitter.IsStationBoundary(part.Text);
        if (thresholdHeader && body.IndexOf('|') is >= 0 and var pipe)
            body = body[(pipe + 1)..].TrimStart();
        else if ((thresholdHeader || part.Section.Kind is SectionKind.Case or SectionKind.Chapter or SectionKind.ModeCost or SectionKind.Anchor
                || part.Section.Kind == SectionKind.Mode && body.StartsWith("+ {", StringComparison.Ordinal))
            && body.IndexOf(" — ", StringComparison.Ordinal) is >= 0 and var dash)
            body = body[(dash + 3)..];

        return body;
    }

    /// <summary>Whether the card has one face (no split, adventure, transforming or modal card).</summary>
    public static bool HasOneFace(CardEntity card) => !card.TypeLine.Contains("//", StringComparison.Ordinal);

    /// <summary>Whether the card's type line, before the dash, names the card type.</summary>
    public static bool IsA(CardEntity card, string cardType) =>
        BeforeDash(card.TypeLine).Contains(cardType, StringComparison.Ordinal);

    /// <summary>The type line before its dash, the supertypes and card types, without cutting a copy of it.</summary>
    internal static ReadOnlySpan<char> BeforeDash(string typeLine) =>
        typeLine.IndexOf('—') is >= 0 and var dash ? typeLine.AsSpan(0, dash) : typeLine;

    /// <summary>An instant or sorcery card with one face and one printed line: that line is all the spell does as
    /// it resolves.</summary>
    public static bool IsInstantOrSorcery(CardEntity card) =>
        HasOneFace(card) && (IsA(card, "Instant") || IsA(card, "Sorcery")) && PrintedLines.Of(card).Count(l => l.Number > 0) == 1;

    /// <summary>The name of a number the families read, 0 to 5 ("two"); null outside them.</summary>
    public static string? NumberWord(int n) => n >= 0 && n < NumberWords.Length ? NumberWords[n] : null;

    /// <summary>The number a word names, 0 to 5; -1 for another word.</summary>
    public static int NumberOf(string word) => Array.IndexOf(NumberWords, word);

    /// <summary>"a" or "an" before a word that begins with a vowel sound (the card types and land types the families name).</summary>
    public static string Article(string word) => "AEIOUaeiou".Contains(word[0]) ? "an" : "a";

    /// <summary>"{U}{B}" for "UB": each character a symbol.</summary>
    public static string Symbols(string mana) => string.Concat(mana.Select(c => "{" + c + "}"));

    /// <summary>"UB" for "{U}{B}".</summary>
    public static string Letters(string symbols) => symbols.Replace("{", "", StringComparison.Ordinal).Replace("}", "", StringComparison.Ordinal);

    /// <summary>Whether <paramref name="rendered"/> (with <c>~</c> for the card's own name) is the printed
    /// <paramref name="line"/> of <paramref name="card"/>: the name is the whole name or what stands before its comma.</summary>
    public static bool Prints(string rendered, string line, CardEntity? card) =>
        rendered == line
        || (card is not null && rendered.Contains(SelfReference.Mark, StringComparison.Ordinal)
            && (SelfReference.Normalise(line, card) == rendered || PrintsAfterItsFace(rendered, line, card)))
        || (card is not null && PrintsAsItsOwnFace(rendered, line, card));

    // A line of one face of an adventurer card is read against that face, so its reading renders without the face's name.
    private static bool PrintsAsItsOwnFace(string rendered, string line, CardEntity card) =>
        card.Layout == "adventure"
        && card.Faces.FirstOrDefault(f => line.StartsWith(f.Name + ": ", StringComparison.Ordinal)) is { } face
        && Prints(rendered, line[(face.Name.Length + 2)..], IndividualFace(face));

    /// <summary>A line of one face of a card with several, as the card's lines carry it ("Face: text"): the face's name
    /// stays as printed (it labels the line, it does not refer to the source) and the text after it is read as any line.</summary>
    private static bool PrintsAfterItsFace(string rendered, string line, CardEntity card) =>
        card.Faces.Select(f => f.Name + ": ").FirstOrDefault(prefix => line.StartsWith(prefix, StringComparison.Ordinal)) is { } face
        && rendered.StartsWith(face, StringComparison.Ordinal)
        && SelfReference.Normalise(line[face.Length..], card) == rendered[face.Length..];
}
