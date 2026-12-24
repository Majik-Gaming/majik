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
        !paragraph.Contains(';') && Joined(paragraph) && NamesAStep(paragraph);

    private static bool Joined(string paragraph) => paragraph.Contains(", ", StringComparison.Ordinal)
        || paragraph.Contains(". ", StringComparison.Ordinal) || paragraph.Contains(" and ", StringComparison.Ordinal);

    // A verb or noun of one of the step kinds, in the middle of a paragraph or at its start.
    private static bool NamesAStep(string paragraph)
    {
        foreach (var word in Verbs)
            if (paragraph.Contains(word, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    private static readonly string[] Verbs = [" life", "discard ", "mill", "scry ", "surveil ", "investigate", "create ", "untap up to ", "may put "];

    private protected override EffectDef? ReadInstruction(Phrase words, IGrammar grammar) => OrderedSteps.Read(words, grammar);

    private protected override bool Accepts(SpellDef spell) =>
        spell.Effect is EffectDef.Instructions steps && !SpellParagraphs.IsComposed(spell) && !IsDrawThenDiscard(steps)
            && steps.Steps.All(OrderedSteps.Independent);

    // "Draw two cards, then discard a card." is the draw-discard row's of the shared spell frame, with its own record.
    private static bool IsDrawThenDiscard(EffectDef.Instructions steps) =>
        steps is { Steps: [EffectDef.Draw, EffectDef.Discard], Joins: [EffectDef.StepJoin.CommaThen], Subjects.Count: 0 };

    private protected override string PartitionOfFrame(SpellDef spell) => "";

    private protected override string Parameters(string partition, SpellDef spell, string words) => words.Replace(',', ';');

    private protected override string? Instruction(LineReading reading) =>
        reading.Parameters.Contains(',') ? null : reading.Parameters.Replace(';', ',');
}
