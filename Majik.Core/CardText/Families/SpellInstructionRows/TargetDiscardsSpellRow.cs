using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families.SpellInstructionRows;

/// <summary>"Target player discards two cards unless they discard an artifact card.": the chosen player, if still legal as
/// the spell resolves, discards (CR 115.1a, 608.2b, 608.2d, 701.9a). Only the "unless" form is read here.</summary>
internal sealed class TargetDiscardsSpellRow : SpellInstructionRow
{
    private const string Before = "target player discards ";
    private const string Unless = " unless they discard ";

    internal override string Id => "target-discards";

    internal override bool Candidate(string paragraph) =>
        paragraph.StartsWith("Target player discards ", StringComparison.Ordinal)
        && paragraph.Contains(" unless ", StringComparison.Ordinal);

    internal override EffectDef? Read(Phrase words, IGrammar grammar)
    {
        var text = words.Text;
        if (!text.StartsWith(Before, StringComparison.Ordinal)
            || DiscardUnlessWords.Read(text.AsSpan(Before.Length), Unless) is not var (count, kind)) return null;
        return new EffectDef.PlayersDiscard(new Drawers.Target(grammar.DeclareTarget(TargetSpec.Player())), count, kind);
    }

    private static string? Written(SpellDef spell) =>
        spell is { Targets: [var target], Effect: EffectDef.PlayersDiscard { Who: Drawers.Target { Slot: 0 } } discard }
        && target == TargetSpec.Player()
        && DiscardUnlessWords.Words(discard.Count, discard.UnlessKind, Unless) is { } rest ? Before + rest : null;

    internal override bool Accepts(SpellDef spell) => Written(spell) is not null;

    internal override string Render(SpellDef spell) => Written(spell)!;
}
