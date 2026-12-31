using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Primitives;

namespace Majik.Core.Definitions;

public abstract partial record CostDef
{
    /// <summary>CR 701.20a: show the chosen hand card until the spell leaves the stack.</summary>
    public sealed record RevealCastCard(CardSubtype? Subtype = null, bool Colorless = false) : CostDef
    {
        private string Noun => Subtype is { } subtype ? SubtypeNames.Printed(subtype) : Colorless ? "colorless creature" : "creature";

        internal override string RequiredCastWords() => $"reveal {LineText.Article(Noun)} {Noun} card from your hand";

        internal override ICost Bind(CostContext context) =>
            throw new NotSupportedException("This reveal pays for a cast (CR 701.20a).");

        internal override IAdditionalCost AsAdditionalCost() =>
            new RevealACardAdditionalCost(RequiredCastWords(), card => Subtype is { } subtype
                ? CurrentCharacteristics.HasSubtype(card, subtype)
                : CurrentCharacteristics.HasType(card, CardType.Creature) && (!Colorless || CardColors.GetColors(card).Count == 0));
    }

    /// <summary>CR 701.4a: choose a matching permanent or reveal a matching card from hand.</summary>
    public sealed record BeholdCastCard(CardSubtype Subtype) : CostDef
    {
        internal override string RequiredCastWords() => new BeholdQuality(Subtype).Description;
        internal override ICost Bind(CostContext context) => new BeholdAdditionalCost(Subtype);
        internal override IAdditionalCost AsAdditionalCost() => new BeholdAdditionalCost(Subtype);
    }
}
