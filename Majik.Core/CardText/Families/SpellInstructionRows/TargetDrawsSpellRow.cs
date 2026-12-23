using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families.SpellInstructionRows;

/// <summary>"Target player draws three cards.": the chosen player, if still legal as the spell resolves, draws them
/// (CR 115.1a, 121.2, 608.2b). "X cards" is the X announced for the spell (CR 107.3a).</summary>
internal sealed class TargetDrawsSpellRow : SpellInstructionRow
{
    private const string Before = "target player draws ";
    private const string Announced = "X cards";

    internal override string Id => "target-draws";

    internal override bool Candidate(string paragraph) =>
        paragraph.StartsWith("Target player draws ", StringComparison.Ordinal);

    internal override EffectDef? Read(Phrase words, IGrammar grammar)
    {
        var text = words.Text;
        if (!text.StartsWith(Before, StringComparison.Ordinal)) return null;
        var rest = text.AsSpan(Before.Length);
        QuantityDef? count = rest is Announced ? QuantityDef.AnnouncedX
            : CardCount.Read(rest) is { } printed ? new QuantityDef.Fixed(printed) : null;
        return count is null ? null
            : new EffectDef.PlayersDraw(new Drawers.Target(grammar.DeclareTarget(TargetSpec.Player())), count);
    }

    private static string? Cards(QuantityDef count) =>
        count == QuantityDef.AnnouncedX ? Announced : count is QuantityDef.Fixed fixedCount ? CardCount.Words(fixedCount.Value) : null;

    internal override bool Accepts(SpellDef spell) =>
        spell is { Targets: [var target], Effect: EffectDef.PlayersDraw { Who: Drawers.Target { Slot: 0 } } draw }
        && target == TargetSpec.Player() && Cards(draw.Count) is not null;

    internal override string Render(SpellDef spell) => Before + Cards(((EffectDef.PlayersDraw)spell.Effect).Count);
}
