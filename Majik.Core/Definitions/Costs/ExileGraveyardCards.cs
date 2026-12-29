using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.CardText.Families;
using Majik.Core.Costs;

namespace Majik.Core.Definitions;

public abstract partial record CostDef
{
    /// <summary>CR 118.8, 701.12a: exile cards of the stated type from the caster's graveyard.</summary>
    public sealed record ExileGraveyardCards(int Count, CardType? Type = null) : CostDef
    {
        internal string Noun => $"{CastCostRows.CountWord(Count)} "
            + (Type is { } type ? $"{type.ToString().ToLowerInvariant()} " : "")
            + (Count == 1 ? "card" : "cards");

        internal override string? RequiredCastWords() =>
            Count is >= 1 and <= 10 && Type is null or CardType.Creature ? $"exile {Noun} from your graveyard" : null;

        internal override ICost Bind(CostContext context) =>
            throw new NotSupportedException("This is a cast cost.");

        internal override IAdditionalCost AsAdditionalCost() =>
            Type is { } type ? new ExileGraveyardCardsAdditionalCost(Count, Noun, card => CurrentCharacteristics.HasType(card, type))
                : new ExileCardsFromGraveyardAdditionalCost(Count);
    }
}
