using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families.SpellInstructionRows;

/// <summary>"Draw a card for each ...", "You gain life equal to ...", "Each opponent loses 1 life for each ...": the spell's
/// controller draws, gains or makes lose an amount counted once as the spell resolves (CR 608.2h, 109.5, 119.3, 121.2).</summary>
internal sealed class CountedAmountSpellRow : SpellInstructionRow
{
    private static readonly string[] Starts = ["Draw ", "You gain ", "You lose ", "Each opponent loses "];

    internal override string Id => "counted";

    private static bool SaysACount(string words) => words.Contains(" for each ", StringComparison.Ordinal)
        || words.Contains(" equal to the number of ", StringComparison.Ordinal);

    internal override bool Candidate(string paragraph)
    {
        if (!SaysACount(paragraph)) return false;
        foreach (var start in Starts)
            if (paragraph.StartsWith(start, StringComparison.Ordinal)) return true;
        return false;
    }

    internal override EffectDef? Read(Phrase words, IGrammar grammar)
    {
        // The grammar declares a target as it reads one, so it is asked only about words that say a count.
        if (!SaysACount(words.Text)) return null;
        var read = grammar.Read<EffectDef>(NodeKind.Effect, words with { AsStep = true });
        return read is not null && Counted(read) ? read : null;
    }

    private static bool Counted(EffectDef effect) => effect switch
    {
        EffectDef.Draw draw => CountQuantityFamily.IsCounted(draw.Count),
        EffectDef.GainLife gain => CountQuantityFamily.IsCounted(gain.Amount),
        EffectDef.LoseLife { Who: LifeLosers.You or LifeLosers.EachOpponent } lose => CountQuantityFamily.IsCounted(lose.Amount),
        _ => false,
    };

    internal override bool Accepts(SpellDef spell) => spell is { Targets.Count: 0 } && Counted(spell.Effect);
}
