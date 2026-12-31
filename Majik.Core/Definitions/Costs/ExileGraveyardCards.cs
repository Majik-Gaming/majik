using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.CardText.Families;
using Majik.Core.Costs;

namespace Majik.Core.Definitions;

public abstract partial record CostDef
{
    /// <summary>CR 118.8, 701.13a: exile cards of the stated type from the caster's graveyard.</summary>
    public sealed record ExileGraveyardCards(int Count, CardType? Type = null, CardType? OrType = null, bool Other = false) : CostDef
    {
        internal string Noun => Other ? Count == 1
            ? $"another {(Type is null ? "" : "creature ")}card"
            : $"{CastCostRows.CountWord(Count)} other {(Type is null ? "" : "creature ")}cards"
            : (Type, OrType) switch
        {
            (CardType.Instant, CardType.Sorcery) => Count == 1 ? "an instant or sorcery card"
                : $"{CastCostRows.CountWord(Count)} instant and/or sorcery cards",
            _ => $"{CastCostRows.CountWord(Count)} "
                + (Type is { } type ? $"{type.ToString().ToLowerInvariant()} " : "")
                + (Count == 1 ? "card" : "cards"),
        };

        internal override string? RequiredCastWords() =>
            Count is >= 1 and <= 10 &&
                (!Other || OrType is null && Type is null or CardType.Creature) &&
                (OrType is null && Type is null or CardType.Creature
                    || (Type, OrType) == (CardType.Instant, CardType.Sorcery))
                ? $"exile {Noun} from your graveyard" : null;

        internal override ICost Bind(CostContext context) =>
            throw new NotSupportedException("This is a cast cost.");

        internal override IAdditionalCost AsAdditionalCost() =>
            // CR 601.2a, 109.1: "other" cards leave out the spell, which can still be in the graveyard when this is asked.
            Other && Type is null ? new ExileGraveyardCardsAdditionalCost(Count, Noun, static _ => true)
                : Type is { } type ? new ExileGraveyardCardsAdditionalCost(Count, Noun, card =>
                CurrentCharacteristics.HasType(card, type) || OrType is { } other && CurrentCharacteristics.HasType(card, other))
                : new ExileCardsFromGraveyardAdditionalCost(Count);
    }
}
