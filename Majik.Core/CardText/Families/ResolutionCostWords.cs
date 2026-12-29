using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>Resolution's proof mask over the shared activation cost vocabulary (CR 118.12).</summary>
internal static class ResolutionCostWords
{
    internal static bool Matches(CostDef cost) => ActivationCostRows.IsFixedMana(cost)
        || cost is CostDef.TapPermanents { PowerCounts: false }
        || cost is CostDef.Sacrifice sacrifice && ReadsSacrifice(sacrifice);

    internal static CostDef? Read(string cost, Phrase phrase, IGrammar grammar)
    {
        if (cost.StartsWith("pay ", StringComparison.OrdinalIgnoreCase) || cost.StartsWith("pays ", StringComparison.OrdinalIgnoreCase))
        {
            var mana = grammar.Read<CostDef.Mana>(NodeKind.Cost, phrase with { Text = cost[(cost.IndexOf(' ') + 1)..] });
            return mana is not null && ActivationCostRows.IsFixedMana(mana) ? mana : null;
        }

        var words = phrase with { Text = SliceInfo.Sentence(cost) };
        if (words.Text.StartsWith("Sacrifice ", StringComparison.Ordinal))
            return grammar.Read<CostDef.Sacrifice>(NodeKind.Cost, words) is { } sacrifice && ReadsSacrifice(sacrifice)
                ? sacrifice : null;
        return TapPermanentsCostFamily.Read(words, resolving: true);
    }

    internal static bool ReadsSacrifice(CostDef.Sacrifice cost) =>
        cost is { Count: 1, Group: null }
        && (cost.Noun == "another creature" || cost is { Filter: ObjectFilter.Or }
            && cost.Noun.Split(' ') is ["a" or "an", _, "or", _]);
}
