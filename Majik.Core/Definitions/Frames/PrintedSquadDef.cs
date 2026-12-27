using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Keywords;
using Majik.Core.ValueObjects;

namespace Majik.Core.Definitions;

/// <summary>CR 702.157. The fixed-mana cost and linked trigger of one printed squad ability.</summary>
internal sealed record PrintedSquadDef(CostDef.Mana Price) : FrameDef
{
    internal const string NameOfKeyword = "Squad";

    internal override void Materialize(FrameBuildContext context)
    {
        if (context.Card is not Permanent bearer || ReadPrice(Price.Cost) is not { } cost)
            throw new NotSupportedException("Printed squad requires a permanent and a positive fixed mana cost.");

        var instance = context.PrintedSquad(cost);
        context.AddMarker(new KeywordAbility(NameOfKeyword, bearer, context.Owner) { Parameter = Price.Cost });
        context.Add(SquadAbility.Build(bearer, context.Owner, instance, restored: null));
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
}
