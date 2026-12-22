using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>
/// "Destroy target nonartifact creature.", "Exile target permanent with mana value 4 or greater." as the one paragraph
/// instruction of a one-face instant or sorcery (CR 113.3a, 115.1a, 608.2b, 701.8, 701.13). The parameters are the verb,
/// the target words with each comma written as " &amp;" and, for "can't be regenerated", a last term. The definition is a
/// <see cref="SpellDef"/> of one target slot and the <see cref="EffectDef.Destroy"/> or <see cref="EffectDef.Exile"/> the
/// effect readers give. The type lists <see cref="DestroyTargetFamily"/> reads stay its lines.
/// </summary>
public sealed class TargetedRemovalSpellFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "targeted-removal-spell";

    /// <summary>The partition of "destroy".</summary>
    public const string Destroys = "destroy";

    /// <summary>The partition of "exile".</summary>
    public const string Exiles = "exile";

    private const string NoRegeneration = "no-regeneration";

    public TargetedRemovalSpellFamily() : base(FamilyName, "CR 113.3a", "CR 115.1a", "CR 601.2c", "CR 608.2b",
        "CR 701.8", "CR 701.13a", "CR 701.19c", "CR 702.12b") => Info = Info with
    {
        Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=348809445",
        Form = ProofForm.Scenarios,
        Partitions = [Destroys, Exiles],
    };

    /// <summary>The partition of a reading.</summary>
    public static string PartitionOf(LineReading reading) =>
        reading.Parameters.StartsWith(Destroys + ";", StringComparison.Ordinal) ? Destroys : Exiles;

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        if (card is null || card.Faces.Count != 0 || !LineText.HasOneFace(card) || !LineText.IsInstantOrSorcery(card))
            return null;
        var bare = LineText.Bare(text);
        if (!bare.StartsWith("Destroy ", StringComparison.Ordinal) && !bare.StartsWith("Exile ", StringComparison.Ordinal)
            || !bare.EndsWith('.') || Spell(SliceInfo.Lower(bare[..^1])) is not { } spell
            // The lines another whole-line family already reads and cites stay its own.
            || new DestroyTargetFamily().Read(card, text) is not null) return null;
        var reading = new LineReading(Name, Parameters(spell));
        return PrintLine(reading) == bare ? reading : null;
    }

    private static SpellDef? Spell(string instruction)
    {
        var session = Grammar.Engine.Start();
        var effect = session.Read<EffectDef>(NodeKind.Effect, new Phrase(instruction));
        return effect is EffectDef.Destroy or EffectDef.Exile && session.Targets.Count == 1
            ? new SpellDef(new Seq<TargetSpec>(session.Targets), effect)
            : null;
    }

    private static string Parameters(SpellDef spell)
    {
        var verb = spell.Effect is EffectDef.Destroy ? Destroys : Exiles;
        var words = TargetPhraseFamily.Print(spell.Targets[0]).Replace(",", " &", StringComparison.Ordinal);
        var rider = spell.Effect is EffectDef.Destroy { CantBeRegenerated: true } ? ";" + NoRegeneration : "";
        return $"{verb};{words}{rider}";
    }

    // The instruction a citation's parameters stand for: only the canonical spelling, the one the reader writes.
    private static (SpellDef Spell, string Instruction)? Of(LineReading reading)
    {
        var parts = reading.Parameters.Split(';');
        if (parts is not ([Destroys or Exiles, _] or [Destroys, _, NoRegeneration])) return null;
        var words = parts[1].Replace(" &", ",", StringComparison.Ordinal);
        var rider = parts.Length < 3 ? ""
            : words.StartsWith("target ", StringComparison.Ordinal) || words.StartsWith("another ", StringComparison.Ordinal)
                || words.StartsWith("up to one ", StringComparison.Ordinal)
                ? ". It can't be regenerated" : ". They can't be regenerated";
        var instruction = $"{parts[0]} {words}{rider}";
        return Spell(instruction) is { } spell && Parameters(spell) == reading.Parameters ? (spell, instruction) : null;
    }

    protected override string? PrintLine(LineReading reading) =>
        reading.Family == Name && reading.Self is null && reading.Rest is null && Of(reading) is var (_, instruction)
            ? SliceInfo.Sentence(instruction) + "."
            : null;

    public override SpellDef? DefineSpell(LineReading reading) =>
        PrintLine(reading) is null ? null : Of(reading)!.Value.Spell;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteSpell(SpellDef spell, string cardName)
    {
        if (spell is not { Targets.Count: 1, Effect: EffectDef.Destroy or EffectDef.Exile }
            || ((IAbilitySourceWriter)new DestroyTargetFamily()).TryWriteSpell(spell, cardName) is not null) return null;
        var writer = new DefinitionSourceWriter(cardName);
        if (TargetSpecSource.TryWrite(spell.Targets[0], writer) is not { } target
            || Of(new LineReading(Name, Parameters(spell))) is not { } read || read.Spell != spell
            || spell.Effect.SourceIn(writer) is not { } effect) return null;
        writer.Namespaces.UnionWith(["Majik.Core.CardText.Families", "Majik.Core.Targeting"]);
        return AbilitySourceCall.Needing($"Spell(static targets => targets.Target({target}),\n            {effect})",
            [.. writer.Namespaces]);
    }
}
