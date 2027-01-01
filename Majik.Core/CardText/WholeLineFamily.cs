using Majik.Core.CardData;

namespace Majik.Core.CardText;

/// <summary>
/// A whole-line family (line-shape proof design 4.5): a node family whose phrase is the printed line and whose node
/// is the whole ability. It reads a line wholly or not at all, renders a reading back as the line, and cites a
/// reading as a done record does (<c>family:name(parameters)</c>) and reads such a citation back.
/// <para>The families of this kind that exist today are proved by the per-card game of each card they claim
/// (<see cref="ProofForm.PerCardGames"/>); step L16 gives each the six scenarios. Their render is the independent
/// check of the reading (6.2): the line a reading renders to must be the printed line, so a reader cannot take
/// a line it does not carry every word of.</para>
/// </summary>
public abstract class WholeLineFamily : INodeFamily<LineReading>
{
    /// <summary>What a render writes for the card's own name; the printed line has the name (CR 201.4).</summary>
    public const string OwnName = SelfReference.Mark;

    private readonly string _name;

    /// <param name="name">The family's name in a citation.</param>
    /// <param name="rules">The Comprehensive Rules the line rests on.</param>
    protected WholeLineFamily(string name, params string[] rules) : this(name, [name], rules)
    {
    }

    /// <summary>A family whose citations name more than one family (the predefined tokens: <c>family:treasure(...)</c>,
    /// <c>family:food(...)</c>), as the done records of the lines it reads already do.</summary>
    /// <param name="name">The family's own name; its id is <c>line.{name}</c>.</param>
    /// <param name="citationNames">The names a citation of this family begins with.</param>
    /// <param name="rules">The Comprehensive Rules the line rests on.</param>
    protected WholeLineFamily(string name, IReadOnlyList<string> citationNames, string[] rules)
    {
        _name = name;
        CitationNames = citationNames;
        Info = new FamilyInfo
        {
            Rules = rules,
            Item = "Majik-Gaming/majik.project#124",
            Form = ProofForm.PerCardGames,
        };
    }

    public string Name => _name;

    /// <summary>The names a citation of this family begins with: its own name, unless it cites under others.</summary>
    public IReadOnlyList<string> CitationNames { get; }

    /// <summary>Whether this family reads no printed line of the pool yet: a family of a keyword action whose mechanism
    /// is proved and whose printed lines have no reader (connive). The reader guard holds it to that.</summary>
    public virtual bool ReadsNoLineYet => false;

    /// <summary>Whether no card a game can play has a line this family reads: the family reads pool lines, but each is on a
    /// card with another line still unread. The claim guard holds it to that, so the first such card removes it.</summary>
    public virtual bool ClaimsNoCardYet => ReadsNoLineYet;

    /// <summary>Whether the family consumes owned modal paragraphs as a unit.</summary>
    protected virtual bool ReadsModalParagraphs => false;

    protected virtual bool ReadsAnchoredChoices => false;

    /// <summary>CR 715.2 — whether the family reads Saga chapter lines. A family opts in with its own proof.</summary>
    protected virtual bool ReadsChapters => false;

    /// <summary>CR 716.2b, 721.2b — whether a line of one face of an adventurer card is read against that face
    /// alone, as the line of a one-face card. A family opts in with its own proof.</summary>
    protected virtual bool ReadsInsetFaces => false;

    /// <summary>CR 722.2a — whether the family reads the lines under a station symbol.</summary>
    protected virtual bool ReadsStationSections => false;

    internal bool ReadsFacesAlone => ReadsInsetFaces;

    // CR 709.3: opt in only when the family's games play its split spell readings.
    internal virtual bool ReadsOrdinarySplitSpells => false;
    internal virtual bool ReadsFuseSpellPair => false;

    /// <summary>Which of its readings of a face an opted-in family claims: one whose proof is per shape names them.</summary>
    protected virtual bool ClaimsOnInsetFace(LineReading reading) => true;

    /// <summary>The texts that every line the family reads holds, all of them, as printed (case-sensitive, self-references not
    /// yet marked). A line without one is turned down before <see cref="ReadLine"/>; a family with none is asked every line.
    /// Declare it beside the reader as <c>{ get; } = [...]</c>, which makes the list once. A wording added to the reader
    /// must hold the texts too: RequiredWordsGuardTests names the printed line that does not.</summary>
    protected virtual IReadOnlyList<string> RequiredWords => [];

    internal bool DeclaresRequiredWords => RequiredWords.Count != 0;

    private bool HasRequiredWords(string text)
    {
        var words = RequiredWords;
        for (var i = 0; i < words.Count; i++)
            if (!text.Contains(words[i], StringComparison.Ordinal)) return false;
        return true;
    }

    private bool ReadsScope(PrintedLine printed) => LineText.IsUnconditional(printed)
        || ReadsModalParagraphs && LineText.IsUnconditionalModal(printed)
        || ReadsAnchoredChoices && LineText.IsUnconditionalAnchoredChoice(printed)
        || ReadsChapters && LineText.IsChapter(printed)
        || ReadsStationSections && LineText.IsUnderStationSymbol(printed);

    /// <summary>Whether an occurrence from the card reaches the family's printed-line reader.</summary>
    internal bool AcceptsPrintedLine(PrintedLine printed) => HasRequiredWords(printed.Text) && ReadsScope(printed);

    public string Id => $"line.{_name}";

    public NodeKind Kind => NodeKind.Ability;

    public Type NodeType => typeof(LineReading);

    public FamilyInfo Info { get; protected set; }

    internal virtual bool ReferencesStayInParagraph(Definitions.SpellDef spell) => false;

    /// <summary>The reading of a whole line, or null when the line is not this family's.</summary>
    protected virtual LineReading? ReadLine(string text, CardEntity? card) => null;

    /// <summary>The line a reading prints as, with <see cref="OwnName"/> for the card's own name; null when the
    /// parameters are not ones the family reads. Written from the reading, never from the line it was read from.</summary>
    protected abstract string? PrintLine(LineReading reading);

    /// <summary>The word of the line the parameters leave out, for a card with no line to read it from; null for none.</summary>
    protected virtual string? SelfOf(CardEntity? card) => null;

    /// <summary>The definition form of a reading (#4625): the ability records it stands for, in printed order, or
    /// null when the family has none yet, and the generator then writes no definition for a card with such a line.</summary>
    public virtual Definitions.Seq<Layers.AbilityDef>? Define(LineReading reading) => null;

    /// <summary><see cref="Define"/> where a part of the line is read against the card that prints it (a quoted ability,
    /// whose bearer is that card).</summary>
    public virtual Definitions.Seq<Layers.AbilityDef>? DefineOn(CardData.CardEntity card, LineReading reading) => Define(reading);

    /// <summary>The spell ability a reading stands for, when the line is the spell ability of an instant or a sorcery
    /// (CR 113.3a, 608.2c) and not an ability of the card, or null (#5990). A reading gives the generator either
    /// abilities (<see cref="Define"/>) or one spell, never both; a family that has neither has no definition form yet.</summary>
    public virtual Definitions.SpellDef? DefineSpell(LineReading reading) =>
        SharedSpellReading(reading) is { } shared
            ? DefinitionGenerator.Readers.OfType<Families.InstructionSpellFamily>().Single().DefineSpell(shared) : null;

    // A historical citation can name a paragraph the shared spell frame already defines.
    private protected virtual LineReading? SharedSpellReading(LineReading reading) => null;

    /// <summary>Why a line that this family's header claims is not read, for the generator's refusal; null when the
    /// line is not the family's.</summary>
    internal virtual string? Refusal(CardEntity card, PrintedLine line) => null;

    /// <summary>The paragraph a spell of this family prints, for the card named <paramref name="self"/>, or null when the
    /// spell is not this family's: what a mode's words are (<see cref="Definitions.EffectDef.Modal"/>).</summary>
    internal virtual string? PrintSpell(Definitions.SpellDef spell, string self) => null;

    public LineReading? Read(Phrase phrase, IGrammar grammar)
    {
        var card = phrase.Card ?? (grammar as Grammar.Session)?.Card;
        if (phrase.Occurrence is not { } printed) return Read(card, phrase.Text);
        return card is not null && printed.RecordText == phrase.Text ? Read(card, printed) : null;
    }

    /// <summary>The printed line with the card's own name, and "this &lt;its own type&gt;", written as <see cref="OwnName"/>, the way a
    /// node family reads it (<see cref="SelfReference.Normalise"/>): a whole-line family matches the mark, never the name.</summary>
    protected static string Normalised(string text, CardEntity card) => SelfReference.Normalise(text, card);

    /// <summary>The reading of <paramref name="text"/> on <paramref name="card"/>, or null.</summary>
    public LineReading? Read(CardEntity? card, string text)
    {
        if (card is null) return HasRequiredWords(text) ? ReadLine(text, null) : null;
        // A detached string can include reminder text or a face name. Check the classified paragraph's text.
        return (LineText.UnconditionalParagraph(card, LineText.Bare(text), ReadsModalParagraphs, ReadsAnchoredChoices, ReadsChapters)
                ?? (ReadsStationSections ? LineText.UnderStationSymbol(card, LineText.Bare(text)) : null)) is { } printed
            && HasRequiredWords(printed.Text)
            ? ReadOwned(printed, card, text) : null;
    }

    /// <summary>Read an occurrence supplied by <see cref="PrintedLines.Of"/> for the specified card.</summary>
    internal LineReading? Read(CardEntity card, PrintedLine printed) =>
        HasRequiredWords(printed.Text) ? ReadIgnoringWords(card, printed) : null;

    /// <summary>Read a printed occurrence with the word check bypassed so the pool guard can find hidden readings.</summary>
    internal LineReading? ReadIgnoringWords(CardEntity card, PrintedLine printed) =>
        PrintedLines.Contains(card, printed) && ReadsScope(printed)
            ? ReadOwned(printed, card, printed.RecordText) : null;

    private LineReading? ReadOwned(PrintedLine printed, CardEntity card, string text)
    {
        if (!ReadsInsetFaces || LineText.AdventurerLine(card, printed) is not var (face, own))
        {
            var reading = ReadPrintedLine(printed, card, text);
            return reading is { Rest: not null } && printed.Face is not null && SplitSpellPrinting.IsFuseSpellPair(card)
                ? reading with { FuseFace = true } : reading;
        }
        return ReadsScope(own) && ReadPrintedLine(own, face, own.Text) is { } read && ClaimsOnInsetFace(read) ? read : null;
    }

    protected virtual LineReading? ReadPrintedLine(PrintedLine printed, CardEntity card, string text) =>
        ReadLine(text, card);

    /// <summary>The parameters of the citation when <paramref name="text"/> is wholly the family's, else null.</summary>
    public string? ParametersOf(CardEntity? card, string text) => Read(card, text)?.Parameters;

    public string Render(LineReading node, IRenderer renderer) => TryRender(node)
        ?? throw new InvalidOperationException($"{Id} does not read the parameters '{node.Parameters}'.");

    /// <summary>The printed line of a reading, or null when it is not this family's.</summary>
    public string? TryRender(LineReading node) => node.Family == Name || CitationNames.Contains(node.Family) ? PrintLine(node) : null;

    private const string FuseFaceCitation = ";fuse-face=";

    /// <summary>What a done record's proof says of a reading.</summary>
    public virtual string Cite(LineReading node)
    {
        var face = node is { FuseFace: true, Rest: { } name } ? FuseFaceCitation + Uri.EscapeDataString(name) : "";
        return $"{CardRecords.FamilyProofPrefix}{node.Family}({node.Parameters}{face})";
    }

    /// <summary>Read each face-qualified wording once when resolving a citation. Occurrence counts
    /// belong to the record and installed operations, since one citation can describe identical lines.</summary>
    protected IEnumerable<LineReading> ReadDistinctPrintedLines(CardEntity card)
    {
        var lines = PrintedLines.Of(card);
        foreach (var text in lines.Where(ReadsScope).Select(line => line.RecordText).Distinct(StringComparer.Ordinal))
            if ((LineText.UnconditionalParagraph(lines, text, ReadsModalParagraphs, ReadsAnchoredChoices, ReadsChapters)
                    ?? (ReadsStationSections ? LineText.UnderStationSymbol(card, text) : null)) is { } printed
                && Read(card, printed) is { } reading)
                yield return reading;
    }

    /// <summary>The reading a citation stands for, as the card has it, or null when it is not a citation of this
    /// family or its parameters are ones the family does not read.</summary>
    public LineReading? Uncite(string citation, CardEntity? card = null)
    {
        if (card is null) return UnciteCore(citation);
        var matches = ReadDistinctPrintedLines(card).Where(reading => Cite(reading) == citation).Distinct().Take(2).ToArray();
        return matches is [var reading] ? reading : null;
    }

    internal LineReading? Uncite(string citation, CardEntity card, PrintedLine printed) =>
        Read(card, printed) is { } reading && Cite(reading) == citation ? reading : null;

    protected virtual LineReading? UnciteCore(string citation, CardEntity? card = null)
    {
        foreach (var name in CitationNames)
        {
            var head = $"{CardRecords.FamilyProofPrefix}{name}(";
            if (!citation.StartsWith(head, StringComparison.Ordinal) || !citation.EndsWith(')')) continue;
            var parameters = citation[head.Length..^1];
            var split = parameters.LastIndexOf(FuseFaceCitation, StringComparison.Ordinal);
            var reading = split < 0 ? new LineReading(name, parameters, SelfOf(card))
                : new LineReading(name, parameters[..split], SelfOf(card),
                    Uri.UnescapeDataString(parameters[(split + FuseFaceCitation.Length)..])) { FuseFace = true };
            return PrintLine(reading) is null ? null : reading;
        }
        return null;
    }
}
