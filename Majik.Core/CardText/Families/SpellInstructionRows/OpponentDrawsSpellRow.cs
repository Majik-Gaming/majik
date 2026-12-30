using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families.SpellInstructionRows;

/// <summary>"Target opponent draws a card.": the chosen opponent, if still legal as the spell resolves, draws
/// (CR 102.2, 115.1a, 608.2b).</summary>
internal sealed class OpponentDrawsSpellRow : SpellInstructionRow
{
    private const string Before = "target opponent draws ";

    internal override string Id => "opponent-draws";

    internal override bool JoinsSteps => true;

    internal override bool Candidate(string paragraph) =>
        paragraph.StartsWith("Target opponent draws ", StringComparison.Ordinal);

    internal override EffectDef? Read(Phrase words, IGrammar grammar) =>
        words.Text.StartsWith(Before, StringComparison.Ordinal) && DrawnCards.Read(words.Text.AsSpan(Before.Length)) is { } count
            ? new EffectDef.PlayersDraw(new Drawers.Target(grammar.DeclareTarget(TargetSpec.Opponent())), count) : null;

    internal override bool Accepts(SpellDef spell) =>
        spell is { Targets: [var target], Effect: EffectDef.PlayersDraw { Who: Drawers.Target { Slot: 0 }, CountedByDrawer: false } draw }
        && target == TargetSpec.Opponent() && DrawnCards.Words(draw.Count) is not null;

    internal override string Render(SpellDef spell) => Print(((EffectDef.PlayersDraw)spell.Effect).Count);
    internal static string Print(QuantityDef count) => Before + DrawnCards.Words(count);
}
