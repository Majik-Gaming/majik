using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families.SpellInstructionRows;

/// <summary>"Draw a card for each ...", "You gain life equal to ...", "Each opponent loses 1 life for each ...": the spell's
/// controller draws, gains or makes lose an amount counted once as the spell resolves (CR 608.2h, 109.5, 119.3, 121.2).</summary>
internal sealed class CountedAmountSpellRow : SpellInstructionRow
{
    private static readonly string[] Starts = ["Draw ", "You gain ", "You lose ", "Each ", "Target "];

    internal override string Id => "counted";

    internal override bool Candidate(string paragraph)
    {
        if (!CountedAmountRow.SaysACount(paragraph)) return false;
        foreach (var start in Starts)
            if (paragraph.StartsWith(start, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    internal override EffectDef? Read(Phrase words, IGrammar grammar)
    {
        // The grammar declares a target as it reads one, so it is asked only about words that say a count.
        if (!Candidate(words.Text)) return null;
        if (!words.ReadsPaidCreature && words.Text.Contains("the sacrificed creature's ", StringComparison.Ordinal))
            words = words with { ReadsPaidCreature = ObjectAmountCosts.SpellPaysOneCreature(words.Card) };
        var read = words.Text.StartsWith("draw ", StringComparison.OrdinalIgnoreCase)
            ? grammar.Read<EffectDef.Draw>(NodeKind.Effect, words with { AsStep = true })
            : CountedAmountRow.ReadCounted(words, grammar);
        return read is not null && Counted(read) ? read : null;
    }

    private static bool Counted(EffectDef effect) =>
        CountedAmountRow.AmountOf(effect) is { } amount && CountedSentence.IsAmount(amount);

    internal override bool Accepts(SpellDef spell) => Counted(spell.Effect)
        && (spell.Targets.Count == 0 || spell.Targets is [var target]
            && (spell.Effect is EffectDef.GainLife { Amount: QuantityDef.TargetPower { SaysTarget: true } }
                ? target == TargetSpec.CreaturePermanent : LoseLifeEffectFamily.IsPlayer(target)));
}
