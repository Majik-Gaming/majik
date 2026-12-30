using Majik.Core.Costs;

namespace Majik.Core.Definitions;

public abstract partial record CostDef
{
    /// <summary>Pay a number of energy counters, "{E}{E}" (CR 107.14, 118.3).</summary>
    public sealed record Energy : CostDef
    {
        public Energy(int amount)
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(amount);
            Amount = amount;
        }

        public int Amount { get; }

        internal override int? OptionalPaymentPoints(Players.Player payer, int times) =>
            payer.EnergyCounters >= Amount * times ? 0 : null;

        internal override ICost Bind(CostContext context) => new PayEnergyCost(Amount);

        internal override (string Words, string Source)? ResourcePrice() =>
            ("Pay " + string.Concat(Enumerable.Repeat("{E}", Amount)), $"new CostDef.Energy({Amount})");

        internal override int PointsGivenUp(Cards.Permanent source) => 1;
    }
}
