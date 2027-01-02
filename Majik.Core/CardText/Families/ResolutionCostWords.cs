using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>Resolution's proof mask over the shared activation cost vocabulary (CR 118.12).</summary>
internal static class ResolutionCostWords
{
    internal static bool Matches(CostDef cost) => ActivationCostRows.IsFixedMana(cost)
        || cost is CostDef.Life { Amount: > 0 }
        || cost is CostDef.TapPermanents { PowerCounts: false }
        || cost is CostDef.PutCounters { Blights: true }
        || cost is CostDef.ReturnPermanents
        || IsSacrifice(cost);

    internal static CostDef? Read(string cost, Phrase phrase, IGrammar grammar)
    {
        if (cost.StartsWith("pay ", StringComparison.OrdinalIgnoreCase) || cost.StartsWith("pays ", StringComparison.OrdinalIgnoreCase))
        {
            if (LifeCostFamily.ReadPrice(SliceInfo.Sentence(cost), "Pay ") is { } life) return life;
            var mana = grammar.Read<CostDef.Mana>(NodeKind.Cost, phrase with { Text = cost[(cost.IndexOf(' ') + 1)..] });
            return mana is not null && ActivationCostRows.IsFixedMana(mana) ? mana : null;
        }

        var words = phrase with { Text = SliceInfo.Sentence(cost) };
        if (words.Text.StartsWith("Blight ", StringComparison.Ordinal))
            return grammar.Read<CostDef.PutCounters>(NodeKind.Cost, words);
        if (words.Text.StartsWith("Sacrifice ", StringComparison.Ordinal))
            return grammar.Read<CostDef.Sacrifice>(NodeKind.Cost, words) is { } sacrifice && ReadsSacrifice(sacrifice)
                ? sacrifice : grammar.Read<CostDef.SacrificeSelf>(NodeKind.Cost, words);
        if (words.Text.StartsWith("Return ", StringComparison.Ordinal))
            return ReturnPermanentsCostFamily.Read(words, resolving: true);
        return TapPermanentsCostFamily.Read(words, resolving: true);
    }

    internal static bool IsSacrifice(CostDef cost) => cost is CostDef.SacrificeSelf
        || cost is CostDef.Sacrifice sacrifice && ReadsSacrifice(sacrifice);

    internal static bool ReadsSacrifice(CostDef.Sacrifice cost) => cost.ResolutionPrice().Supported;

    // The spell continuation still has the original proof mask.
    internal static bool OriginalSacrifice(CostDef.Sacrifice cost) =>
        cost is { Count: 1, Group: null }
        && (cost.Noun == "another creature" || cost is { Filter: ObjectFilter.Or }
            && (cost.Noun.StartsWith("a ", StringComparison.Ordinal) || cost.Noun.StartsWith("an ", StringComparison.Ordinal))
            && cost.Noun.AsSpan().Count(' ') == 3 && cost.Noun.Contains(" or ", StringComparison.Ordinal));
}
