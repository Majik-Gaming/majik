using System.Globalization;
using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText;

/// <summary>One paragraph of an instant or sorcery dealing fixed damage to one unrestricted creature. Its controller
/// chooses the creature while casting (CR 115.1a, 601.2c). If the target is still legal (CR 608.2b), the spell deals the
/// damage through the shared replacement and prevention path (CR 120.2, 120.4b). The other paragraphs and faces each
/// need their own proof. The generator refuses layouts and spell instructions it cannot compose.</summary>
/// <remarks>
/// The caster may choose a creature of any controller. A paragraph beside another instruction, or on a card of several faces,
/// is read too; every other line still needs its own proof (#6121).
/// </remarks>
public sealed class TargetedDamageFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "targeted-damage";
    private const string Spell = SpellFrame;
    private const string Creature = "creature";
    private const string Target = "target creature";

    /// <summary>The one partition: the frame of an instant or sorcery's own spell ability. A creature that deals the
    /// damage as it enters or dies, or as a cost-colon activation, is another frame with its own partition (#6103, #5953).</summary>
    public const string SpellFrame = "spell";

    public TargetedDamageFamily() : base(FamilyName, "CR 115.1a", "CR 120.2", "CR 120.3e", "CR 120.4b", "CR 601.2c", "CR 608.2b",
        "CR 707.10") =>
        Info = Info with { Item = "Majik-Gaming/majik#6121", Form = ProofForm.Scenarios, Partitions = [SpellFrame] };

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        if (card is null || !text.Contains(" damage to " + Target + ".", StringComparison.Ordinal)) return null;
        var bare = LineText.Bare(text);
        var readings = PrintedLines.Of(card).Where(line => line.Number > 0 && line.RecordText == bare)
            .Select(line => ReadPrinted(line, card)).Distinct().ToArray();
        return readings is [var reading] ? reading : null;
    }

    private static LineReading? ReadPrinted(PrintedLine line, CardEntity card)
    {
        if (line.IsModal || line.Section.Kind != SectionKind.None
            || FixedDamagePhrase.Read(line.Text, Target) is not { } phrase || phrase.Source == OwnName) return null;

        var face = card;
        if (line.Face is { } label)
        {
            if (card.Faces.Where(f => f.Name == label).Take(2).ToArray() is not [var printedFace]) return null;
            face = new CardEntity { Name = printedFace.Name, TypeLine = printedFace.TypeLine ?? "" };
        }
        else if (card.Faces.Count != 0 || !LineText.HasOneFace(card)) return null;

        if ((!LineText.IsA(face, "Instant") && !LineText.IsA(face, "Sorcery"))
            || !SelfReference.IsWholeReference(phrase.Source, face)) return null;

        var reading = new LineReading(FamilyName, $"{Spell};{phrase.Amount};{Creature}", phrase.Source, line.Face);
        if (FrameOf(reading) is not { } frame) return null;
        var grammar = Grammar.Engine.Start();
        return grammar.Read<TargetSpec>(NodeKind.Filter, new Phrase(Target)) == frame.Targets[0] ? reading : null;
    }

    protected override string? PrintLine(LineReading reading)
    {
        if (FrameOf(reading) is not { Effect: EffectDef.DealDamage { Amount: QuantityDef.Fixed amount } } frame) return null;
        var text = FixedDamagePhrase.Print(reading.Self!, DefinitionLiterals.Number(amount.Value), frame.Targets[0].Description);
        return reading.Rest is { } label ? $"{label}: {text}" : text;
    }

    protected override string SelfOf(CardEntity? card) => OwnName;

    public override LineReading? Uncite(string citation, CardEntity? card = null)
    {
        if (card is null) return base.Uncite(citation);
        var readings = PrintedLines.Of(card).Where(line => line.Number > 0)
            .Select(line => ReadPrinted(line, card))
            .OfType<LineReading>().Where(reading => Cite(reading) == citation).Distinct().ToArray();
        return readings is [var reading] ? reading : null;
    }

    public override SpellDef? DefineSpell(LineReading reading) => FrameOf(reading);

    AbilitySourceCall? IAbilitySourceWriter.TryWriteSpell(SpellDef spell, string cardName) =>
        spell.Effect is EffectDef.DealDamage { Amount: QuantityDef.Fixed amount } && spell == SpellFor(amount.Value)
            ? AbilitySourceCall.Needing("Spell(static targets => targets.Target(TargetSpec.CreaturePermanent),\n"
                + $"            new EffectDef.DealDamage(new Affected.Target(0), new QuantityDef.Fixed({DefinitionLiterals.Number(amount.Value)})))",
                "Majik.Core.Targeting")
            : null;

    private static SpellDef? FrameOf(LineReading reading) =>
        reading.Family == FamilyName && IsLineFragment(reading.Self) && (reading.Rest is null || IsLineFragment(reading.Rest))
        && reading.Parameters.Split(';') is [Spell, var digits, Creature]
        && int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var amount)
        && digits == DefinitionLiterals.Number(amount)
            ? SpellFor(amount)
            : null;

    private static bool IsLineFragment(string? text) =>
        !string.IsNullOrWhiteSpace(text) && text == text.Trim() && !text.Any(char.IsControl);

    private static SpellDef? SpellFor(int amount) => amount > 0
        ? new(Seq.Of(TargetSpec.CreaturePermanent), new EffectDef.DealDamage(new Affected.Target(0), new QuantityDef.Fixed(amount)))
        : null;
}
