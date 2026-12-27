using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families.SpellInstructionRows;

/// <summary>CR 500.8, 505.1b, 603.7. One paragraph both books the phases and names the combat to wait for.</summary>
internal sealed class InsertedCombatUntapSpellRow : SpellInstructionRow
{
    private const string Opening = "After the second main phase this turn,";
    private const string Words = "after the second main phase this turn, there's an additional combat phase followed by an additional main phase. At the beginning of that combat, untap all creatures that attacked this turn";
    private static readonly SpellDef Shape = new(Seq<TargetSpec>.Empty,
        new EffectDef.AdditionalCombatAfterSecondMain(new Affected.CreaturesThatAttackedThisTurn()));

    internal override string Id => "inserted-combat-untap";
    internal override bool Candidate(string paragraph) => paragraph.StartsWith(Opening, StringComparison.Ordinal);
    internal override EffectDef? Read(Phrase words, IGrammar grammar) => words.Text == Words ? Shape.Effect : null;
    internal override bool Accepts(SpellDef spell) => spell == Shape;
    internal override string? Render(SpellDef spell) => Accepts(spell) ? Words : null;
}
