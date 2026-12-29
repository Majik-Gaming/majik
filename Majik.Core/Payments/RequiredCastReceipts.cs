using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Definitions;

namespace Majik.Core.Payments;

/// <summary>CR 400.7, 608.2h, 707.10: keep what was given up in the original cast,
/// including the last known characteristics of each object.</summary>
internal static class RequiredCastReceipts
{
    internal static PaidObjectCost? BeforePayment(TotalCost cost, IAdditionalCost part, int index)
    {
        if (part is IRecordsPaidObjects
            || cost.Spend.ObjectNominations?.GetValueOrDefault(index) is not { Objects.Count: > 0 } choice)
            return null;
        if (cost.Spell is not Card { Definition: { } printed } source
            || !HasRequiredPrice(printed.AnnouncedFace(source) ?? printed.Faces[0])) return null;
        ObjectCostAction? action = part switch
        {
            DiscardACardAdditionalCost or DiscardCardsAdditionalCost => ObjectCostAction.Discard,
            ExileGraveyardCardsAdditionalCost or ExileCardsFromGraveyardAdditionalCost => ObjectCostAction.Exile,
            ReturnAPermanentAdditionalCost or ReturnPermanentYouControlAdditionalCost => ObjectCostAction.Return,
            MinusCounterOnCreatureAdditionalCost => ObjectCostAction.Counter,
            ITapChoiceCost => ObjectCostAction.Tap,
            _ => null,
        };
        return action is { } operation
            ? new(index, operation, [.. choice.Objects.OfType<Card>().Select(card => new PaidObject(card.Ref, PaidObjectView.Of(card)))])
            : null;
    }

    private static bool HasRequiredPrice(FaceDef face)
    {
        for (var i = 0; i < face.Abilities.Count; i++)
            if (face.Abilities[i] is CastWayDef) return true;
        return false;
    }
}
