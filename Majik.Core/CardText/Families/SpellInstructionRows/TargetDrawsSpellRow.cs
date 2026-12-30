using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families.SpellInstructionRows;

/// <summary>"Target player draws three cards.": the chosen player, if still legal as the spell resolves, draws them
/// (CR 115.1a, 121.2, 608.2b). "X cards" is the X announced for the spell (CR 107.3a).</summary>
internal sealed class TargetDrawsSpellRow : SpellInstructionRow
{
    private const string Before = "target player draws ";

    internal override string Id => "target-draws";

    internal override bool JoinsSteps => true;

    internal override bool Candidate(string paragraph) =>
        paragraph.StartsWith("Target player draws ", StringComparison.Ordinal);

    internal override EffectDef? Read(Phrase words, IGrammar grammar)
    {
        var text = words.Text;
        if (!text.StartsWith(Before, StringComparison.Ordinal)) return null;
        var count = DrawnCards.Read(text.AsSpan(Before.Length));
        return count is null ? null
            : new EffectDef.PlayersDraw(new Drawers.Target(grammar.DeclareTarget(TargetSpec.Player())), count);
    }

    internal override bool Accepts(SpellDef spell) =>
        spell is { Targets: [var target], Effect: EffectDef.PlayersDraw { Who: Drawers.Target { Slot: 0 }, CountedByDrawer: false } draw }
        && target == TargetSpec.Player() && DrawnCards.Words(draw.Count) is not null;

    internal override string Render(SpellDef spell) => Print(((EffectDef.PlayersDraw)spell.Effect).Count);

    internal static string Print(QuantityDef count) => Before + DrawnCards.Words(count);

    internal static EffectDef? ReadJoinedX(string text, IGrammar grammar) =>
        text == "target player draws X cards"
            ? new EffectDef.PlayersDraw(new Drawers.Target(grammar.DeclareTarget(TargetSpec.Player())), QuantityDef.AnnouncedX)
            : null;
}
