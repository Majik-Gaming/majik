using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families.SpellInstructionRows;

/// <summary>"You and target opponent each draw three cards.": one instruction, so both draw in turn order (CR 121.2c), and
/// with its only target illegal the spell does nothing, "you" included (CR 608.2b).</summary>
internal sealed class YouAndOpponentDrawSpellRow : SpellInstructionRow
{
    private const string Before = "you and target opponent each draw ";

    internal override string Id => "you-and-opponent-draw";

    internal override bool Candidate(string paragraph) =>
        paragraph.StartsWith("You and target opponent each draw ", StringComparison.Ordinal);

    internal override EffectDef? Read(Phrase words, IGrammar grammar) =>
        words.Text.StartsWith(Before, StringComparison.Ordinal) && DrawnCards.Read(words.Text.AsSpan(Before.Length)) is { } count
            ? new EffectDef.PlayersDraw(new Drawers.YouAnd(new Drawers.Target(grammar.DeclareTarget(TargetSpec.Opponent()))), count)
            : null;

    internal override bool Accepts(SpellDef spell) =>
        spell is
        {
            Targets: [var target],
            Effect: EffectDef.PlayersDraw { Who: Drawers.YouAnd { Others: Drawers.Target { Slot: 0 } }, CountedByDrawer: false } draw,
        } && target == TargetSpec.Opponent() && DrawnCards.Words(draw.Count) is not null;

    internal override string Render(SpellDef spell) => Before + DrawnCards.Words(((EffectDef.PlayersDraw)spell.Effect).Count);
}
