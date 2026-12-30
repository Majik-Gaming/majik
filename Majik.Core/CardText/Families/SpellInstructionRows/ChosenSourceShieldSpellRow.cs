using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families.SpellInstructionRows;

internal sealed class ChosenSourceShieldSpellRow : SpellInstructionRow
{
    internal override string Id => "chosen-source-shield";

    internal override bool Candidate(string paragraph) => ChosenSourceShieldWords.Candidate(paragraph);

    internal override bool ReadsLeaning(string paragraph) => Candidate(paragraph);

    internal override bool ReferencesStayInParagraph => true;

    internal override EffectDef? Read(Phrase words, IGrammar grammar) => ChosenSourceShieldWords.Read(words);

    internal override bool Accepts(SpellDef spell) => spell is
        { Targets.Count: 0, Effect: EffectDef.PreventNextFromChosenSource { Quality: not ObjectFilter.HasChosenColor } };

    internal override string? Render(SpellDef spell, string self) => spell.Effect is EffectDef.PreventNextFromChosenSource shield
        ? ChosenSourceShieldWords.Render(shield, self) : null;
}
