using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>
/// "Destroy target nonartifact creature.", "Exile target permanent with mana value 4 or greater." as a spell paragraph of a
/// one-face instant or sorcery (CR 113.3a, 115.1a, 608.2b, 701.8, 701.13), read by <see cref="SpellLineFamily"/>. The
/// parameters are the verb, the target words with each comma written as " &amp;" and a last term for "can't be regenerated"
/// or for the mana value the destroyed permanent must have (CR 608.2c). The definition is a <see cref="SpellDef"/> of one target slot and the <see cref="EffectDef.Destroy"/> or
/// <see cref="EffectDef.Exile"/> the effect readers give. The type lists <see cref="DestroyTargetFamily"/> reads stay its
/// lines.
/// </summary>
public sealed class TargetedRemovalSpellFamily : SpellLineFamily
{
    public const string FamilyName = "targeted-removal-spell";

    /// <summary>The partition of "destroy".</summary>
    public const string Destroys = "destroy";

    /// <summary>The partition of "exile".</summary>
    public const string Exiles = "exile";

    private const string NoRegeneration = "no-regeneration";
    private const string AtMost = "at-most=";

    public TargetedRemovalSpellFamily() : base(FamilyName, "CR 113.3a", "CR 115.1a", "CR 601.2c", "CR 608.2b",
        "CR 701.8", "CR 701.13a", "CR 701.19c", "CR 702.12b") => Info = Info with
    {
        Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=348809445",
        Form = ProofForm.Scenarios,
        Partitions = [Destroys, Exiles],
    };

    /// <summary>The partition of a reading.</summary>
    public static string PartitionOf(LineReading reading) => Head(reading) == Destroys ? Destroys : Exiles;

    protected override IReadOnlyList<string> RequiredWords { get; } = ["target "];

    private protected override bool Candidate(string paragraph) =>
        paragraph.StartsWith("Destroy ", StringComparison.Ordinal) || paragraph.StartsWith("Exile ", StringComparison.Ordinal);

    private protected override EffectDef? ReadInstruction(Phrase words, IGrammar grammar) =>
        grammar.Read<EffectDef>(NodeKind.Effect, words);

    private protected override bool Accepts(SpellDef spell) =>
        spell is { Targets.Count: 1, Effect: EffectDef.Destroy or EffectDef.Exile };

    private protected override string PartitionOfFrame(SpellDef spell) =>
        spell.Effect is EffectDef.Destroy ? Destroys : Exiles;

    // "Destroy target artifact or creature.": a list of card types stays that family's.
    private protected override IReadOnlyList<WholeLineFamily> Earlier => [new DestroyTargetFamily()];

    // Its files on main import this for every target.
    private protected override IEnumerable<string> Imports(string target) =>
        base.Imports(target).Append("Majik.Core.CardText.Families");

    private protected override string Parameters(string partition, SpellDef spell, string words)
    {
        var target = TargetPhraseFamily.Print(spell.Targets[0]).Replace(",", " &", StringComparison.Ordinal);
        var rider = spell.Effect switch
        {
            EffectDef.Destroy { CantBeRegenerated: true } => ";" + NoRegeneration,
            EffectDef.Destroy { OnlyWithManaValue.Value.Printed: { } value } => $";{AtMost}{DefinitionLiterals.Number(value)}",
            _ => "",
        };
        return $"{partition};{target}{rider}";
    }

    private protected override string? Instruction(LineReading reading)
    {
        var parts = reading.Parameters.Split(';');
        if (parts is not ([Destroys or Exiles, _] or [Destroys, _, _])) return null;
        var words = parts[1].Replace(" &", ",", StringComparison.Ordinal);
        if (parts is [_, _, var term] && term.StartsWith(AtMost, StringComparison.Ordinal))
            return $"{parts[0]} {words}{DestroyEffectFamily.IfManaValue}{term[AtMost.Length..]} or less";
        if (parts.Length > 2 && parts[2] != NoRegeneration) return null;
        var rider = parts.Length < 3 ? ""
            : words.StartsWith("target ", StringComparison.Ordinal) || words.StartsWith("another ", StringComparison.Ordinal)
                || words.StartsWith("up to one ", StringComparison.Ordinal)
                ? ". It can't be regenerated" : ". They can't be regenerated";
        return $"{parts[0]} {words}{rider}";
    }
}
