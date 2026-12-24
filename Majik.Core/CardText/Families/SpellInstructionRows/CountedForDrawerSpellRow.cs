using Majik.Core.Definitions;
using Majik.Core.Game;

namespace Majik.Core.CardText.Families.SpellInstructionRows;

/// <summary>"Each player draws a card for each creature card in their graveyard.": the noun is <see cref="CountNoun"/>'s, said
/// of the player drawing and counted for each of them as the spell resolves, before anyone draws (CR 121.2c, 608.2h).</summary>
internal sealed class CountedForDrawerSpellRow : SpellInstructionRow
{
    private const string Before = "each player draws a card for each ";
    private const string Theirs = " in their graveyard";

    // The words CountNoun reads once the drawer is "you".
    private const string Yours = " in your graveyard";

    internal override string Id => "counted-for-drawer";

    internal override bool Candidate(string paragraph) =>
        paragraph.StartsWith("Each player draws a card for each ", StringComparison.Ordinal)
        && paragraph.Contains(Theirs, StringComparison.Ordinal);

    internal override EffectDef? Read(Phrase words, IGrammar grammar)
    {
        var text = words.Text;
        if (!text.StartsWith(Before, StringComparison.Ordinal) || !text.EndsWith(Theirs, StringComparison.Ordinal)
            || CountNoun.Read(text[Before.Length..^Theirs.Length] + Yours, plural: false) is not { } counted) return null;
        return new EffectDef.PlayersDraw(
            new Drawers.Each(DamagedPlayers.Each), new QuantityDef.InView(counted), CountedByDrawer: true);
    }

    private static string? Noun(QuantityDef count) =>
        count is QuantityDef.InView view && CountNoun.Print(view.Expression, plural: false) is { } printed
        && printed.EndsWith(Yours, StringComparison.Ordinal)
            ? printed[..^Yours.Length] : null;

    internal override bool Accepts(SpellDef spell) =>
        spell is
        {
            Targets.Count: 0,
            Effect: EffectDef.PlayersDraw { Who: Drawers.Each { Group: DamagedPlayers.Each }, CountedByDrawer: true } draw,
        } && Noun(draw.Count) is not null;

    internal override string Render(SpellDef spell) => Before + Noun(((EffectDef.PlayersDraw)spell.Effect).Count) + Theirs;
}
