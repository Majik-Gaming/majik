using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families.SpellInstructionRows;

/// <summary>The spell paragraph and mode for the whole-hand discard and redraw (CR 608.2c, 700.2c).</summary>
internal sealed class WholeHandRedrawSpellRow : SpellInstructionRow
{
    internal override string Id => "whole-hand-redraw";

    internal override bool Candidate(string paragraph) => WholeHandRedrawPhrase.Starts(paragraph);

    internal override bool ReadsLeaning(string paragraph) => Candidate(paragraph);

    internal override bool JoinsSteps => true;

    internal override EffectDef? Read(Phrase words, IGrammar grammar) => WholeHandRedrawPhrase.Read(words, grammar);

    internal override bool Accepts(SpellDef spell) =>
        WholeHandRedrawPhrase.Matches(spell.Effect) && WholeHandRedrawPhrase.Takes(spell.Effect, spell.Targets);
}
