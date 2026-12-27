using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardData.Parsing;
using Majik.Core.Cards;
using Majik.Core.ValueObjects;

namespace Majik.Core.Definitions;

/// <summary>CR 702.157. The fixed-mana cost of one printed squad ability.</summary>
internal sealed record PrintedSquadDef(CostDef.Mana Price) : FrameDef
{
    internal const string NameOfKeyword = "Squad";

    internal override void Materialize(FrameBuildContext context)
    {
        if (context.Card is not Permanent bearer || ReadPrice(Price.Cost) is not { } cost)
            throw new NotSupportedException("Printed squad requires a permanent and a positive fixed mana cost.");

        context.PrintedSquad(cost);
        context.AddMarker(new KeywordAbility(NameOfKeyword, bearer, context.Owner) { Parameter = Price.Cost });
    }

    internal static ManaCost? ReadPrice(string? text)
    {
        try
        {
            return PrintedCastCostParser.FixedMana(text) is { TotalValue: > 0 } mana
                && mana.ToBraceString() == text ? mana : null;
        }
        catch (OverflowException)
        {
            return null;
        }
    }

    internal static void RecordPrices(Permanent card, string? text)
    {
        if (text is null || !text.Contains(NameOfKeyword, StringComparison.OrdinalIgnoreCase)) return;
        var ordinal = 0;
        foreach (var keyword in PrintedKeywordLines.Parse(text))
        {
            if (keyword.Name != NameOfKeyword) continue;
            if (ReadPrice(keyword.Parameter) is { } price) card.AddPrintedSquad(price, ordinal);
            else card.UnreadSquadCost ??= keyword.Printed;
            ordinal++;
        }
    }
}
