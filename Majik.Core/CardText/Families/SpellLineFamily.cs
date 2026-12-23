using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>
/// The shared frame of a spell paragraph, a printed line of an instant or sorcery that says what the spell does as it
/// resolves (CR 113.3a, 608.2c): the card shape, the reading with its print check, the citation and its way back, the
/// definition and its C#, with the targets the instruction declares (CR 601.2c). A family supplies the instruction only:
/// <see cref="Candidate"/>, <see cref="ReadInstruction"/>, <see cref="Accepts"/> and <see cref="PartitionOfFrame"/>, and
/// names in <see cref="Earlier"/> the writers whose spells are theirs.
/// </summary>
/// <remarks>
/// The card's other lines are not asked: each is its own family's to read, and the definition generator refuses a card with a
/// line no family reads. Refused: a mode, a paragraph of a section or of a quotation, and a paragraph that leans on another
/// one ("instead", "kicked", "the chosen", "this way"), which the frame reads alone.
/// <para>Citation: <c>partition;words</c>, the commas written <c>%2C</c>, since card records separate citations with commas.
/// A family that keeps an older citation overrides <see cref="Parameters"/> and <see cref="Instruction"/>.</para>
/// </remarks>
public abstract class SpellLineFamily : WholeLineFamily, IAbilitySourceWriter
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

    /// <summary>The writers that can write a spell of this shape and keep it: two families never write one spell.</summary>
    private protected virtual IReadOnlyList<IAbilitySourceWriter> Earlier => [];

    /// <summary>The face the line is a paragraph of, as a card with that face's characteristics, or null: the card itself, when
    /// it has one face. A family that reads a paragraph of a card of several faces says which.</summary>
    private protected virtual CardEntity? FaceOf(PrintedLine printed, CardEntity card) =>
        printed.Face is null && card.Faces.Count == 0 && LineText.HasOneFace(card) ? card : null;

    /// <summary>The words the grammar is asked, and a citation stands for.</summary>
    private protected virtual string Words(string paragraph) => SliceInfo.Lower(paragraph[..^1]);

    /// <summary>The paragraph those words print as.</summary>
    private protected virtual string Paragraph(string words) => SliceInfo.Sentence(words) + ".";

    /// <summary>The words by which the paragraph names its own card, when it does.</summary>
    private protected virtual string? SelfIn(string words) => null;

    /// <summary>Whether the card itself can print this paragraph: its own name, its cost, a line an earlier family owns.</summary>
    private protected virtual bool Fits(string words, CardEntity face, PrintedLine printed) => true;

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
        if (!paragraph.EndsWith('.') || LeansOnAnother(paragraph)) return null;
        var words = Words(paragraph);
        if (ReadSpell(words, face) is not { } spell || !Fits(words, face, printed)) return null;
        var reading = Reading(spell, words, printed.Face);
        return PrintLine(reading) == (printed.Face is null ? paragraph : $"{printed.Face}: {paragraph}") ? reading : null;
    }

    private static bool LeansOnAnother(string paragraph)
    {
        foreach (var words in Leaning)
            if (paragraph.Contains(words, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    // The instruction read whole, when the family takes it.
    private SpellDef? ReadSpell(string words, CardEntity face)
    {
        var session = Grammar.Engine.Start(face);
        if (ReadInstruction(new Phrase(words, face), session) is not { } effect) return null;
        var spell = new SpellDef(new Seq<TargetSpec>(session.Targets), effect);
        return Accepts(spell) ? spell : null;
    }

    private LineReading Reading(SpellDef spell, string words, string? face) =>
        new(Name, Parameters(PartitionOfFrame(spell), spell, words), SelfIn(words), face);

    /// <summary>The spell a citation's reading stands for: only the canonical spelling, the one the reader writes.</summary>
    private protected SpellDef? SpellOf(LineReading reading)
    {
        if (reading.Family != Name || (reading.Rest is { } label && !IsLineFragment(label))
            || Instruction(reading) is not { } words) return null;
        var fixture = new CardEntity { Name = reading.Self ?? Fixture, TypeLine = "Instant", ManaCost = "{X}" };
        return ReadSpell(words, fixture) is { } spell && Reading(spell, words, reading.Rest) == reading ? spell : null;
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
        var paragraph = Paragraph(Instruction(reading)!);
        return reading.Rest is { } face ? $"{face}: {paragraph}" : paragraph;
    }

    public override string Cite(LineReading node) => base.Cite(node).Replace(",", "%2C", StringComparison.Ordinal);

    public override SpellDef? DefineSpell(LineReading reading) =>
        SpellOf(reading) is { } spell && Write(spell, reading.Self ?? "") is not null ? spell : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteSpell(SpellDef spell, string cardName) =>
        Accepts(spell) && !Earlier.Any(writer => writer.TryWriteSpell(spell, cardName) is not null) && Cites(spell)
            ? Write(spell, cardName) : null;

    // A spell whose citation would not read back as itself is never written: no record could cite it.
    private protected virtual bool Cites(SpellDef spell) =>
        SpellOf(new LineReading(Name, Parameters(PartitionOfFrame(spell), spell, Rendered(spell)))) == spell;

    // The words the grammar prints the instruction as; empty when it cannot, which a citation kept by parameters allows.
    private static string Rendered(SpellDef spell)
    {
        try
        {
            var session = Grammar.Engine.Start();
            session.UseTargets([.. spell.Targets]);
            return session.Render(NodeKind.Effect, spell.Effect);
        }
        catch (InvalidOperationException) { return ""; }
    }

    /// <summary>The C# of a target of the spell.</summary>
    private protected virtual string? TargetSource(TargetSpec target, DefinitionSourceWriter writer) =>
        TargetSpecSource.TryWrite(target, writer);

    /// <summary>The namespaces the written spell needs, beyond those its records asked the writer for.</summary>
    private protected virtual IEnumerable<string> Imports(IReadOnlyList<string> targets)
    {
        yield return "Majik.Core.CardText.Families";
        yield return "Majik.Core.Targeting";
    }

    private AbilitySourceCall? Write(SpellDef spell, string cardName)
    {
        var writer = new DefinitionSourceWriter(cardName);
        var targets = new List<string>(spell.Targets.Count);
        foreach (var target in spell.Targets)
        {
            if (TargetSource(target, writer) is not { } source) return null;
            targets.Add(source);
        }

        if (spell.Effect.SourceIn(writer) is not { } effect) return null;
        var declare = targets switch
        {
            [] => "static _ => { }",
            [var one] => $"static targets => targets.Target({one})",
            _ => $"static targets => {{ {string.Concat(targets.Select(target => $"targets.Target({target}); "))}}}",
        };
        if (targets.Count > 0) writer.Namespaces.UnionWith(Imports(targets));
        return AbilitySourceCall.Needing($"Spell({declare},\n            {effect})", [.. writer.Namespaces]);
    }
}
