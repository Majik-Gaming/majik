using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families.SpellInstructionRows;

/// <summary>"Exile [this card's name]", the last instruction of a spell or its own paragraph (CR 201.5, 608.2n).</summary>
internal sealed class ExileThisSpellRow : SpellInstructionRow
{
    private const string Verb = "exile ";

    internal override string Id => "exile-this-spell";

    internal override bool JoinsSteps => true;

    // One sentence that names no target: the paragraphs the exile rows read are not asked twice.
    internal override bool Candidate(string paragraph) =>
        paragraph.StartsWith("Exile ", StringComparison.Ordinal)
        && paragraph.IndexOf('.') == paragraph.Length - 1
        && !paragraph.Contains("target", StringComparison.Ordinal);

    internal override EffectDef? Read(Phrase words, IGrammar grammar)
    {
        if (!words.Text.StartsWith(Verb, StringComparison.OrdinalIgnoreCase)) return null;
        var named = words.Text[Verb.Length..];
        return SelfReference.IsWholeReference(named, words.Card) ? new EffectDef.ExileThisSpell(named) : null;
    }

    internal override bool Accepts(SpellDef spell) => Render(spell) is not null;

    internal override string? Render(SpellDef spell) =>
        spell is { Targets.Count: 0, Effect: EffectDef.ExileThisSpell exile } ? Verb + exile.PrintedReference : null;
}
