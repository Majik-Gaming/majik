using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>
/// The shared frame of a spell paragraph, a printed line of an instant or sorcery that says what the spell does as it
/// resolves (CR 113.3a, 608.2c): the card shape, the reading with its print check, the citation and its way back, the
/// definition and its C#, with the targets the instruction declares (CR 601.2c), the words it names its own card by
/// (CR 201.5) and the X only a cost with {X} announces (CR 601.2b). A family supplies the instruction only:
/// <see cref="Candidate"/>, <see cref="ReadInstruction"/>, <see cref="Accepts"/> and <see cref="PartitionOfFrame"/>, and
/// names in <see cref="Earlier"/> the families whose lines and spells are theirs: the frame neither reads nor writes those.
/// </summary>
/// <remarks>
/// The card's other lines are not asked: each is its own family's to read, and the definition generator refuses a card with a
/// line no family reads. Refused: a mode, a paragraph of a section or of a quotation, and a paragraph that leans on another
/// one ("instead", "kicked", "the chosen", "this way"), which the frame reads alone.
/// <para>Citation: <c>partition;words</c>, the commas written <c>%2C</c>, since card records separate citations with commas.
/// A family that keeps an older citation overrides <see cref="Parameters"/> and <see cref="Instruction"/>.</para>
/// </remarks>
public abstract class SpellLineFamily : WholeLineFamily, IAbilitySourceWriter, ISpellParagraph
{
    // A fixture for reading a citation back without its card: a spell whose cost has an X, so that "X damage" reads back.
    private const string Fixture = "Fixture";

    // Words that take their meaning from another paragraph, or from how the spell was cast.
    private static readonly string[] Leaning = [" instead", "kicked", "the chosen", "this way"];

    private protected SpellLineFamily(string name, params string[] rules) : base(name, rules)
    {
    }

    /// <summary>A cheap test of the paragraph's words, before anything is read. It allocates nothing.</summary>
    private protected abstract bool Candidate(string paragraph);

    /// <summary>The instruction of <paramref name="words"/>, the paragraph without its last period, or null. Its targets are
    /// declared in <paramref name="grammar"/>, in the order printed.</summary>
    private protected abstract EffectDef? ReadInstruction(Phrase words, IGrammar grammar);

    /// <summary>Whether the spell's effect and targets are the family's.</summary>
    private protected abstract bool Accepts(SpellDef spell);

    /// <summary>The partition of a spell the family accepts.</summary>
    private protected abstract string PartitionOfFrame(SpellDef spell);

    /// <summary>The narrower families that own a line or a spell before this one, the one order of ownership: a line one of
    /// them reads is not read here, and a spell one of them writes is not written here.</summary>
    private protected virtual IReadOnlyList<WholeLineFamily> Earlier => [];

    /// <summary>Whether the family also reads a paragraph printed on one face of a card of several.</summary>
    private protected virtual bool ReadsPrintedFaces => false;

    /// <summary>A whole spell the family reads from the words as a unit, targets and all, or null. It checks that its own
    /// records say those words.</summary>
    private protected virtual (SpellDef Spell, string? Self)? ReadWhole(string words, CardEntity face) => null;

    /// <summary>Whether the family reads this paragraph although it leans on how the spell was cast.</summary>
    private protected virtual bool ReadsLeaning(string paragraph) => false;

    /// <summary>The words by which the paragraph names its own card (CR 201.5), or null: the ones its effect keeps. A family
    /// whose effect keeps none reads them from <paramref name="words"/>.</summary>
    private protected virtual string? SelfIn(SpellDef spell, string words) => spell.Effect.SelfWordsIn(words);

    private protected virtual string Parameters(string partition, SpellDef spell, string words) => $"{partition};{words}";

    /// <summary>The words a citation's parameters stand for, or null when they are not the family's.</summary>
    private protected virtual string? Instruction(LineReading reading) =>
        reading.Parameters.IndexOf(';') is var at and >= 0 ? reading.Parameters[(at + 1)..] : null;

    /// <summary>The partition of a reading of this family, as its citation begins.</summary>
    private protected static string Head(LineReading reading) =>
        reading.Parameters.IndexOf(';') is var at and >= 0 ? reading.Parameters[..at] : "";

    protected override LineReading? ReadPrintedLine(PrintedLine printed, CardEntity card, string text)
    {
        if (!Candidate(printed.Text) || FaceOf(printed, card) is not { } face
            || (!LineText.IsA(face, "Instant") && !LineText.IsA(face, "Sorcery"))) return null;
        var paragraph = LineText.Bare(printed.Text);
        if (!(paragraph.EndsWith('.') || paragraph.EndsWith('"')) || paragraph.EndsWith(".\".", StringComparison.Ordinal)
            || (LeansOnAnother(paragraph) && !ReadsLeaning(paragraph))) return null;
        var words = Words(paragraph, face);
        if (ReadSpell(words, face) is not { } read || IsAnEarlierFamilys(card, printed)) return null;
        if (read.Spell.PaidKind is OptionalPriceKind.Bargain or OptionalPriceKind.Teamwork
            && !OptionalCastPriceFamily.Prints(face, read.Spell.PaidKind)) return null;
        // CR 107.3c: a value first read at resolution cannot determine what this cast pays.
        if (read.Spell.Effect is EffectDef.WhereX { AmountPlacement: CountedSentence.Placement.DefinedX }
            && face.ManaCost?.Contains("{X}", StringComparison.Ordinal) == true) return null;
        var reading = Reading(read.Spell, words, read.Self, printed.Face, face);
        if (reading.Self is { } self && (self == OwnName || !SelfReference.IsWholeReference(self, face))) return null;
        return PrintLine(reading) is { } back
            && LineText.Prints(back, printed.Face is null ? paragraph : $"{printed.Face}: {paragraph}", face) ? reading : null;
    }

    // A loop, not a lambda: a captured line would be allocated for every line of the pool, before Candidate is asked.
    private bool IsAnEarlierFamilys(CardEntity card, PrintedLine printed)
    {
        foreach (var family in Earlier)
            if (family.Read(card, printed) is not null) return true;
        return false;
    }

    // The face the line is a paragraph of, as a card with that face's characteristics (CR 201.5, 712.6), or null.
    private CardEntity? FaceOf(PrintedLine printed, CardEntity card)
    {
        if (printed.Face is not { } label)
            return card is { Faces.Count: 0, Layout: null or "normal" } && LineText.HasOneFace(card) ? card : null;
        var split = ReadsOrdinarySplitSpells && SplitSpellPrinting.IsOrdinarySpellPair(card)
            || (ReadsOrdinarySplitSpells || ReadsFuseSpellPair) && SplitSpellPrinting.IsFuseSpellPair(card);
        if ((!ReadsPrintedFaces && !split) || card.Faces.Where(f => f.Name == label).Take(2).ToArray() is not [var face])
            return null;
        return split ? LineText.IndividualFace(face)
            : new CardEntity { Name = face.Name, TypeLine = face.TypeLine ?? "", ManaCost = face.ManaCost };
    }

    /// <summary>The words the grammar is asked, and a citation stands for: in lower case but for a name the paragraph begins
    /// with. A family whose citation was written with the card's name as <see cref="WholeLineFamily.OwnName"/> overrides it.</summary>
    private protected virtual string Words(string paragraph, CardEntity face)
    {
        var words = paragraph.EndsWith('.') ? paragraph[..^1] : paragraph;
        return SelfReference.MarkNames(words, face, OwnName).StartsWith(OwnName, StringComparison.Ordinal)
            ? words : SliceInfo.Lower(words);
    }

    internal static bool LeansOnAnother(string paragraph)
    {
        foreach (var words in Leaning)
            if (paragraph.Contains(words, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    // The instruction read whole, when the family takes it.
    private (SpellDef Spell, string? Self)? ReadSpell(string words, CardEntity face)
    {
        if (ReadWhole(words, face) is { } whole) return Accepts(whole.Spell) ? whole : null;
        var session = Grammar.Engine.Start(face);
        if (ReadInstruction(new Phrase(words, face), session) is not { } effect) return null;
        var spell = new SpellDef(new Seq<TargetSpec>(session.Targets), effect);
        var self = SelfIn(spell, words);
        return Accepts(spell) && Says(spell, self ?? face.Name, words)
            && (!spell.ReadsAnnouncedX || AnnouncesX(face))
                ? (spell, self) : null;
    }

    // CR 107.3a: X is announced for {X} in the mana cost, or for life paid as the spell is cast.
    internal static bool AnnouncesX(CardEntity face) => face.ManaCost?.Contains("{X}", StringComparison.Ordinal) == true
        || face.OracleText?.Contains("As an additional cost to cast this spell, pay X life.", StringComparison.Ordinal) == true;

    private LineReading Reading(SpellDef spell, string words, string? self, string? face, CardEntity? card) =>
        new(Name, Parameters(PartitionOfFrame(spell), spell, words), self, face) { NamedSource = NamedQualityWords.SourceFor(words, card) };

    /// <summary>The spell a citation's reading stands for: only the canonical spelling, the one the reader writes.</summary>
    private protected SpellDef? SpellOf(LineReading reading)
    {
        if (reading.Family != Name || (reading.Rest is { } label && !IsLineFragment(label))
            || Instruction(reading) is not { } words) return null;
        var fixture = new CardEntity { Name = reading.NamedSource ?? reading.Self ?? Fixture, TypeLine = "Instant", ManaCost = "{X}" };
        return ReadSpell(words, fixture) is { } read && Reading(read.Spell, words, read.Self, reading.Rest, fixture) == reading with { FuseFace = false }
            ? read.Spell : null;
    }

    private protected static bool IsLineFragment(string? text)
    {
        if (string.IsNullOrWhiteSpace(text) || text != text.Trim()) return false;
        foreach (var c in text)
            if (char.IsControl(c)) return false;
        return true;
    }

    protected override string? PrintLine(LineReading reading)
    {
        if (SpellOf(reading) is null) return null;
        var words = Instruction(reading)!;
        var paragraph = SliceInfo.Sentence(words) + (words.EndsWith('"') ? "" : ".");
        return reading.Rest is { } face ? $"{face}: {paragraph}" : paragraph;
    }

    public override string Cite(LineReading node) => base.Cite(node).Replace(",", "%2C", StringComparison.Ordinal);

    // The way back from a citation alone, with no card to read it from, gives the commas back.
    protected override LineReading? UnciteCore(string citation, CardEntity? card = null) =>
        base.UnciteCore(citation.Replace("%2C", ",", StringComparison.Ordinal), card);

    EffectDef? ISpellParagraph.ReadIn(LineReading reading, CardEntity face, IGrammar session) =>
        SpellOf(reading) is { } alone && Instruction(reading) is { } words
            ? ReadInstruction(new Phrase(words, (reading.NamedSource ?? reading.Self) is not { } name ? face
                : new CardEntity { Name = name, TypeLine = face.TypeLine, ManaCost = face.ManaCost }), session)
            : null;

    public sealed override SpellDef? DefineSpell(LineReading reading) =>
        SpellOf(reading) is { } spell && Write(spell, reading.Self ?? "") is not null ? spell : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteSpell(SpellDef spell, string cardName) =>
        Writes(spell, cardName) ? Write(spell, cardName) : null;

    /// <summary>Whether this family writes <paramref name="spell"/> into a definition.</summary>
    private protected virtual bool Writes(SpellDef spell, string cardName) =>
        Accepts(spell)
        && !Earlier.OfType<IAbilitySourceWriter>().Any(writer => writer.TryWriteSpell(spell, cardName) is not null) && Cites(spell, cardName);

    // A spell whose citation would not read back as itself is never written: no record could cite it.
    // CR 201.5. A joined instruction can keep its source name in one step and need it supplied in another.
    private bool Cites(SpellDef spell, string cardName) =>
        Render(spell, spell.Effect.SelfWords ?? Fixture) is { } words
        && SpellOf(Reading(spell, words, SelfIn(spell, words), face: null,
            card: words.Contains(NamedQualityWords.NameMarker, StringComparison.Ordinal)
                ? new CardEntity { Name = cardName, TypeLine = "Instant", ManaCost = "{X}" } : null)) == spell;

    /// <summary>Whether <paramref name="words"/> are words of <paramref name="spell"/>: the ones it is rendered as, or
    /// for a family that reads a second printed wording of the same instruction, that too.</summary>
    private protected virtual bool Says(SpellDef spell, string self, string words) => Render(spell, self) == words;

    /// <summary>The words <paramref name="spell"/> prints as, from its records alone, or null when they have no wording: a
    /// paragraph is read only when they are its words, so no word of it is dropped. <paramref name="self"/> is the card's name
    /// for a family whose effect keeps none.</summary>
    private protected virtual string? Render(SpellDef spell, string self)
    {
        try
        {
            var session = Grammar.Engine.Start();
            session.UseTargets([.. spell.Targets]);
            return spell.Effect is EffectDef.Instructions steps
                ? OrderedSteps.Render(steps, session) : session.Render(NodeKind.Effect, spell.Effect);
        }
        catch (InvalidOperationException) { return null; }
    }

    /// <summary>The words this family writes <paramref name="spell"/> as, when it is one of its own, for a step of a
    /// joined line (<see cref="SpellStepReader"/>).</summary>
    internal string? StepWords(SpellDef spell, string self) => Accepts(spell) ? Render(spell, self) : null;

    internal override string? PrintSpell(SpellDef spell, string self) =>
        StepWords(spell, self) is { } words ? SliceInfo.Sentence(words) + "." : null;

    /// <summary>The namespaces a target's C# needs, beyond those its records asked the writer for.</summary>
    private protected virtual IEnumerable<string> Imports(string target)
    {
        yield return "Majik.Core.Targeting";
        if (target.StartsWith("TargetSpec.", StringComparison.Ordinal)) yield break;
        yield return "Majik.Core.CardText.Families";
        if (target.Contains("CardType.", StringComparison.Ordinal)) yield return "Majik.Core.Cards.Types";
        if (target.Contains("ZoneType.", StringComparison.Ordinal)) yield return "Majik.Core.Zones";
        foreach (var name in TargetSpecSource.NamespacesOf(target)) yield return name;
    }

    /// <summary>The C# of the spell from its declaration of targets and its effect. A family whose files were written another
    /// way keeps their layout.</summary>
    private protected virtual string Call(string declare, string effect) => $"Spell({declare},\n            {effect})";

    private AbilitySourceCall? Write(SpellDef spell, string cardName)
    {
        var writer = new DefinitionSourceWriter(cardName);
        var targets = new List<string>(spell.Targets.Count);
        foreach (var target in spell.Targets)
        {
            if (TargetSpecSource.TryWrite(target, writer, spell.Effect, targets.Count) is not { } source) return null;
            targets.Add(source);
            writer.Namespaces.UnionWith(Imports(source));
        }

        if (spell.Effect.SourceIn(writer) is not { } effect) return null;
        string? kickedSource = null;
        if (spell.Kicked is { } kicked)
        {
            var kickedTargets = new List<string>(kicked.Targets.Count);
            foreach (var target in kicked.Targets)
            {
                if (TargetSpecSource.TryWrite(target, writer) is not { } source) return null;
                kickedTargets.Add(source);
                writer.Namespaces.UnionWith(Imports(source));
            }

            if (kicked.Effect.SourceIn(writer) is not { } kickedEffect) return null;
            var list = kickedTargets.Count == 0 ? "Seq<TargetSpec>.Empty" : $"Seq.Of({string.Join(", ", kickedTargets)})";
            writer.Namespaces.Add("Majik.Core.Targeting");
            kickedSource = $"kicked: new SpellDef({list},\n                {kickedEffect})"
                + (spell.Wording == KickedWording.Extra ? "" : $",\n            wording: KickedWording.{spell.Wording}")
                + (spell.PaidKind == OptionalPriceKind.Kicker ? "" : $",\n            paidKind: OptionalPriceKind.{spell.PaidKind}");
        }

        var declare = targets switch
        {
            [] => "static _ => { }",
            [var one] => $"static targets => targets.Target({one})",
            _ => $"static targets => {{ {string.Concat(targets.Select(target => $"targets.Target({target}); "))}}}",
        };
        var call = Call(declare, effect);
        return AbilitySourceCall.Needing(kickedSource is null ? call : $"{call[..^1]},\n            {kickedSource})", [.. writer.Namespaces]);
    }
}
