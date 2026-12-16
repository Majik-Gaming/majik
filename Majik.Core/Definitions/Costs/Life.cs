using Majik.Core.Costs;

namespace Majik.Core.Definitions;

public abstract partial record CostDef
{
    /// <summary>Pay a fixed amount of life (CR 119.4).</summary>
    public sealed record Life : CostDef
    {
        public Life(int amount)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(amount);
            Amount = amount;
        }

        public int Amount { get; }

        internal override ICost Bind(CostContext context) => new PayLifeCost(Amount);
    }
}
