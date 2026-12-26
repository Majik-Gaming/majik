using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families.SpellInstructionRows;

/// <summary>A fixed private look at your own library, with a mandatory order and an optional shuffle (CR 401.4, 701.20e,
/// 701.24). Reads the whole paragraph; modes, other players' libraries and joined instructions have their own frames.</summary>
internal sealed class ReorderLibraryTopSpellRow : SpellInstructionRow
{
    private const string Tail = " cards of your library, then put them back in any order";
    private const string Shuffle = ". You may shuffle";

    internal override string Id => "reorder-library-top";

    internal override bool Candidate(string paragraph) =>
        paragraph.StartsWith("Look at the top ", StringComparison.Ordinal) &&
        paragraph.Contains(Tail, StringComparison.Ordinal);

    internal override EffectDef? Read(Phrase words, IGrammar grammar)
    {
        const string start = "look at the top ";
        var text = words.Text.AsSpan();
        if (!text.StartsWith(start, StringComparison.Ordinal)) return null;
        var mayShuffle = text.EndsWith(Shuffle, StringComparison.Ordinal);
        if (mayShuffle) text = text[..^Shuffle.Length];
        if (!text.EndsWith(Tail, StringComparison.Ordinal)) return null;
        var number = text[start.Length..^Tail.Length];
        return LineText.NumberOf(number.ToString()) is >= 2 and var count
            ? new EffectDef.ReorderLibraryTop(count, mayShuffle) : null;
    }

    internal override bool Accepts(SpellDef spell) =>
        spell is { Targets.Count: 0, Effect: EffectDef.ReorderLibraryTop { Count: >= 2 } reorder }
        && LineText.NumberWord(reorder.Count) is not null;

    internal override string Render(SpellDef spell)
    {
        var reorder = (EffectDef.ReorderLibraryTop)spell.Effect;
        return $"look at the top {LineText.NumberWord(reorder.Count)}{Tail}{(reorder.MayShuffle ? Shuffle : "")}";
    }
}
