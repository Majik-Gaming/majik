using Majik.Core.Definitions;
using Majik.Core.Game;

namespace Majik.Core.CardText.Families.SpellInstructionRows;

/// <summary>"Each player draws X cards.": everybody draws in turn order, and nobody is targeted (CR 115.1, 121.2c).
/// "X cards" is the X announced for the spell (CR 107.3a).</summary>
internal sealed class EachPlayerDrawsSpellRow : SpellInstructionRow
{
    private const string Before = "each player draws ";

    internal override string Id => "each-draws";

    internal override bool Candidate(string paragraph) =>
        paragraph.StartsWith("Each player draws ", StringComparison.Ordinal);

    internal override EffectDef? Read(Phrase words, IGrammar grammar) =>
        words.Text.StartsWith(Before, StringComparison.Ordinal) && DrawnCards.Read(words.Text.AsSpan(Before.Length)) is { } count
            ? new EffectDef.PlayersDraw(new Drawers.Each(DamagedPlayers.Each), count) : null;

    internal override bool Accepts(SpellDef spell) =>
        spell is
        {
            Targets.Count: 0,
            Effect: EffectDef.PlayersDraw { Who: Drawers.Each { Group: DamagedPlayers.Each }, CountedByDrawer: false } draw,
        } && DrawnCards.Words(draw.Count) is not null;

    internal override string Render(SpellDef spell) => Before + DrawnCards.Words(((EffectDef.PlayersDraw)spell.Effect).Count);
}
