using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>
/// A choice of distinct modes, the one spell ability of a one-face instant or sorcery (CR 113.3a, 601.2b, 700.2). The
/// family reads the frame only: the header, the choice, the slots and the printed order. Each mode is read as a whole
/// one-line spell (<see cref="OneLineSpell"/>), so the proof of a mode is the proof of the family that reads it; one mode
/// no family reads refuses the whole line. The definition is a targetless <see cref="SpellDef"/> of an
/// <see cref="EffectDef.Modal"/> whose modes keep their own targets (CR 700.2c), in printed order (CR 608.2c).
/// <para>Citation: <c>header;family~words|family~words</c>, the commas written <c>%2C</c>.</para>
/// </summary>
public class ModalSpellFamily : WholeLineFamily, IAbilitySourceWriter, IKickedSpellWriter
{
    public const string FamilyName = "modal-spell";

    private const string Bullet = "• ";
    internal const string Fixture = "Mode Fixture";

    // A null maximum means any number of the printed modes. "Both" requires exactly two printed options (CR 700.2).
    private protected readonly record struct Header(string Words, string Key, int Min, int? Max, int? Count = null,
        ModeLimit? Limit = null, OptionalPriceKind? BothWith = null)
    {
        public bool Fits(int modes) => modes >= 2 && (Count is null || Count == modes);
    }

    private static readonly Header[] ModalHeaders =
    [
        new("Choose one —", "one", 1, 1),
        new("Choose one. If this spell was cast using teamwork, choose both instead.", "one-teamwork-both",
            1, 1, Count: 2, BothWith: OptionalPriceKind.Teamwork),
        new("Choose one or both —", "one-or-both", 1, 2, Count: 2),
        new("Choose one or more —", "one-or-more", 1, null),
        new("Choose two —", "two", 2, 2),
    ];

    private readonly Header[] _headers;

    public ModalSpellFamily() : this(FamilyName, ModalHeaders, "CR 113.3a", "CR 601.2b", "CR 601.2c", "CR 608.2b",
        "CR 608.2c", "CR 700.2", "CR 700.2a", "CR 700.2c", "CR 707.10")
    {
        Info = Info with { Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=348738002" };
    }

    private protected ModalSpellFamily(string name, Header[] headers, params string[] rules) : base(name, rules) =>
        _headers = headers;

    protected override bool ReadsModalParagraphs => true;

    protected override LineReading? ReadPrintedLine(PrintedLine printed, CardEntity card, string text)
    {
        if (HeaderOf(printed, card) is not { } header) return null;
        var modes = new List<string>(printed.Parts.Count - 1);
        string? self = null;
        foreach (var mode in printed.Parts.Skip(1))
        {
            if (WordsOf(mode) is not { } words
                || OneLineSpell.ReadWithFamily(words, FaceOf(words, card.Name)) is not { } read) return null;
            if (read.Spell.Effect is EffectDef.WhereX { AmountPlacement: CountedSentence.Placement.DefinedX }
                && card.ManaCost?.Contains("{X}", StringComparison.Ordinal) == true) return null;
            if (read.Spell.Effect.ReadsAnnouncedX && TokenBatchCount.IsVariableCreation(read.Spell.Effect)
                && card.ManaCost?.Contains("{X}", StringComparison.Ordinal) != true) return null;
            if (read.Reading.Self is { } named && self is not null && named != self) return null;
            // A mode whose reading keeps no word for the card still says its name (CR 201.5).
            self ??= read.Reading.Self ?? (words.Contains(card.Name, StringComparison.Ordinal) ? card.Name : null);
            modes.Add($"{read.Family.Name}~{words}");
        }

        var reading = new LineReading(Name, $"{header.Key};{string.Join('|', modes)}", self);
        // A line whose modes have no definition form is not claimed: no game could play it.
        return PrintLine(reading) is { } back && LineText.Prints(back, LineText.Bare(text), card)
            && DefineSpell(reading) is not null ? reading : null;
    }

    internal override string? Refusal(CardEntity card, PrintedLine line)
    {
        if (HeaderOf(line, card) is null) return null;
        foreach (var mode in line.Parts.Skip(1))
        {
            if (WordsOf(mode) is not { } words || OneLineSpell.Read(words, FaceOf(words, card.Name)) is null)
                return $"the mode \"{mode.Text}\" is not read whole as a spell";
        }

        return "its modes have no definition form";
    }

    private protected Header? HeaderOf(PrintedLine printed, CardEntity card)
    {
        if (printed is not { Face: null, IsModal: true, Parts: [var header, _, _, ..] }
            || card.Layout is not (null or "normal") || card.Faces.Count != 0 || !LineText.HasOneFace(card)
            || !(LineText.IsA(card, "Instant") || LineText.IsA(card, "Sorcery"))) return null;
        foreach (var known in _headers)
            if (known.Words == header.Text && known.Fits(printed.Parts.Count - 1)
                && (known.BothWith is not { } price || OptionalCastPriceFamily.Prints(card, price))) return known;
        return null;
    }

    // The face a mode's words are read on: the same for every reading of them, so one card reads each mode once. Only a
    // mode that says the card's name is read under it.
    private static CardEntity FaceOf(string words, string? name) => new()
    {
        Name = name is not null && words.Contains(name, StringComparison.Ordinal) ? name : Fixture,
        TypeLine = "Instant",
        ManaCost = words.Contains(CountedSentence.WhereX, StringComparison.Ordinal) ? "{0}" : "{X}",
    };

    // The words of a mode without its bullet and its last period, or null for a mode of any other shape. A mode that ends
    // in a quotation keeps it whole.
    private static string? WordsOf(LinePart mode) =>
        mode.Section.Kind == SectionKind.Mode && mode.Text.StartsWith(Bullet, StringComparison.Ordinal)
        && mode.Text.AsSpan(Bullet.Length).IndexOfAny('|', '~') < 0
            ? Unended(mode.Text[Bullet.Length..]) : null;

    private static string? Unended(string text) =>
        text.EndsWith('.') ? text[..^1] : text.EndsWith(".\"", StringComparison.Ordinal) ? text : null;

    private Header? Parse(LineReading reading, out string[] modes)
    {
        modes = [];
        if (reading.Family != Name || reading.Rest is not null
            || reading.Parameters.IndexOf(';') is not (> 0 and var at)) return null;
        modes = reading.Parameters[(at + 1)..].Split('|');
        foreach (var known in _headers)
            if (known.Key == reading.Parameters[..at] && known.Fits(modes.Length))
                return known.Limit is not null && modes.Distinct(StringComparer.Ordinal).Count() != modes.Length
                    ? null : known;
        return null;
    }

    // Each mode's words and the spell they make, read again by the family the citation names.
    private static List<(string Words, SpellDef Spell)>? ModesOf(LineReading reading, string[] cited)
    {
        var modes = new List<(string, SpellDef)>(cited.Length);
        foreach (var entry in cited)
        {
            if (entry.IndexOf('~') is not (> 0 and var at)) return null;
            var words = entry[(at + 1)..];
            if (OneLineSpell.ReadWithFamily(words, FaceOf(words, reading.Self)) is not { } read || read.Family.Name != entry[..at]) return null;
            modes.Add((words, read.Spell));
        }

        return modes;
    }

    protected override string? PrintLine(LineReading reading) =>
        Parse(reading, out var cited) is { } header && ModesOf(reading, cited) is { } modes
            ? header.Words + string.Concat(modes.Select(mode => $" {Bullet}{OneLineSpell.Ended(mode.Words)}"))
            : null;

    public override string Cite(LineReading node) => base.Cite(node).Replace(",", "%2C", StringComparison.Ordinal);

    protected override LineReading? UnciteCore(string citation, CardEntity? card = null) =>
        base.UnciteCore(citation.Replace("%2C", ",", StringComparison.Ordinal), card);

    public override SpellDef? DefineSpell(LineReading reading)
    {
        if (LineReadingCache.Current is not { } cache) return DefineUncached(reading);
        // Claiming a modal line already validates its spell. Reuse it when the generator builds the card.
        var definitions = cache.ModalDefinitions ??= [];
        if (definitions.TryGetValue(reading, out var known)) return known;
        var spell = DefineUncached(reading);
        definitions[reading] = spell;
        return spell;
    }

    private SpellDef? DefineUncached(LineReading reading)
    {
        if (Parse(reading, out var cited) is not { } header || ModesOf(reading, cited) is not { } modes) return null;
        var built = new List<ModeDef>(modes.Count);
        foreach (var (words, spell) in modes)
        {
            // A mode's prompt is derived from its typed records: words the records do not print are never claimed.
            if (ModeOf(spell, OneLineSpell.Ended(words), reading.Self) is not { } mode) return null;
            built.Add(mode);
        }

        var options = new Seq<ModeDef>(built);
        var ordinary = new EffectDef.Modal(header.Min, header.Max ?? built.Count, options, header.Limit);
        var whole = header.BothWith is { } paid
            ? new SpellDef(default, ordinary, new SpellDef(default, new EffectDef.Modal(2, 2, options)), KickedWording.Extra, paid)
            : new SpellDef(default, ordinary);
        return Write(whole, reading.Self ?? "") is null ? null : whole;
    }

    // The mode whose derived words are the printed ones, or a second wording of the same records that reads back as this
    // spell ("each creature and each planeswalker"): the prompt then says what the printed mode says.
    private static ModeDef? ModeOf(SpellDef spell, string text, string? self)
    {
        ModeDef? reworded = null;
        foreach (var name in new[] { null, self ?? Fixture })
        {
            try
            {
                var mode = EffectDef.Modal.CreateMode(spell.Targets, spell.Effect, name);
                if (mode.Text == text) return mode;
                if (reworded is null && Unended(mode.Text) is { } words
                    && OneLineSpell.Read(words, FaceOf(words, name ?? self)) is { } again
                    && again.Spell.Targets == spell.Targets && again.Spell.Effect == spell.Effect)
                    reworded = mode;
            }
            catch (InvalidOperationException) { }
        }

        return reworded;
    }

    private protected static AbilitySourceCall? Write(SpellDef spell, string cardName)
    {
        if (spell is not { Targets.Count: 0, Effect: EffectDef.Modal modal }) return null;
        var writer = new DefinitionSourceWriter(cardName);
        if (SourceOf(modal) is not { } source) return null;
        var price = "";
        if (spell.Kicked is { } paid)
        {
            if (spell.PaidKind != OptionalPriceKind.Teamwork || modal is not { Min: 1, Max: 1, Limit: null }
                || modal.Modes.Count != 2 || paid is not { Targets.Count: 0, Effect: EffectDef.Modal { Min: 2, Max: 2, Limit: null } both }
                || both.Modes != modal.Modes || SourceOf(both) is not { } paidSource) return null;
            price = $", kicked: new SpellDef(default, {paidSource}), paidKind: OptionalPriceKind.{spell.PaidKind}";
        }
        return AbilitySourceCall.Needing($"Spell(static _ => {{ }}, {source}{price})", [.. writer.Namespaces]);

        string? SourceOf(EffectDef.Modal options) =>
            (options.Modes.Any(mode => mode.Targets.Count > 0) ? null : options.SourceIn(writer)) ?? options.TargetedSourceIn(writer);
    }

    private protected virtual AbilitySourceCall? WriteSpell(SpellDef spell, string cardName) =>
        spell.Effect is EffectDef.Modal modal
        && _headers.Any(header => header.Limit == modal.Limit
            && header.BothWith == (spell.Kicked is null ? null : spell.PaidKind))
        && modal.Modes.All(mode => Unended(mode.Text) is { } words
            && OneLineSpell.Read(words, FaceOf(mode.Text, cardName))
                is { } read && read.Spell.Targets == mode.Targets && read.Spell.Effect == mode.Effect)
            ? Write(spell, cardName) : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteSpell(SpellDef spell, string cardName) => WriteSpell(spell, cardName);
}
