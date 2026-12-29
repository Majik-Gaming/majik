using Majik.Core.CardText.Families;
using Majik.Core.Costs;

namespace Majik.Core.Definitions;

public abstract partial record CostDef
{
    /// <summary>Discard from the payer's hand at random after the other costs (CR 601.2h, 701.9b).</summary>
    public sealed record RandomDiscard(int Count) : CostDef
    {
        public int Count { get; } = Count > 0 ? Count : throw new ArgumentOutOfRangeException(nameof(Count));

        internal override int? OptionalPaymentPoints(Players.Player payer, int times) => Count * times * 2;

        internal override ICost Bind(CostContext context) => new RandomDiscardAdditionalCost(Count);
        internal override IAdditionalCost AsAdditionalCost() => new RandomDiscardAdditionalCost(Count);
        internal override string? RequiredCastWords() => Count switch
        {
            1 => "discard a card at random",
            <= 10 => $"discard {CastCostRows.CountWord(Count)} cards at random",
            _ => null,
        };
    }
}
