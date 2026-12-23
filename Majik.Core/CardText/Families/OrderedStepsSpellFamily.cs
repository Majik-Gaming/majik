using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>"You draw two cards and lose 2 life.", "Target player loses 3 life and you gain 3 life.": two or more
/// instructions as one spell paragraph of an instant or sorcery (CR 113.3a), done in the order printed (CR 608.2c) with no
/// state-based action or priority between them (CR 704.3), read by <see cref="SpellLineFamily"/>. A spell whose every target
/// is illegal as it resolves does none of them (CR 608.2b). The reading is <see cref="OrderedSteps"/>'s. The parameters are
/// the paragraph in lower case without its period, each comma written as a semicolon.</summary>
public sealed class OrderedStepsSpellFamily : SpellLineFamily
{
    public const string FamilyName = "ordered-steps-spell";

    public OrderedStepsSpellFamily() : base(FamilyName, "CR 113.3a", "CR 119.3", "CR 121.1", "CR 608.2b", "CR 608.2c",
        "CR 704.3") => Info = Info with { Item = OrderedSteps.Item };

    // Keep catalog misses out of the grammar.
    private protected override bool Candidate(string paragraph) =>
        !paragraph.Contains(';') && paragraph.Contains(" life", StringComparison.Ordinal);

    private protected override EffectDef? ReadInstruction(Phrase words, IGrammar grammar) => OrderedSteps.Read(words, grammar);

    private protected override bool Accepts(SpellDef spell) =>
        spell.Effect is EffectDef.Instructions steps && !SpellParagraphs.IsComposed(spell) && steps.Steps.All(OrderedSteps.Independent);

    private protected override string PartitionOfFrame(SpellDef spell) => "";

    private protected override string Parameters(string partition, SpellDef spell, string words) => words.Replace(',', ';');

    private protected override string? Instruction(LineReading reading) =>
        reading.Parameters.Contains(',') ? null : reading.Parameters.Replace(';', ',');
}
