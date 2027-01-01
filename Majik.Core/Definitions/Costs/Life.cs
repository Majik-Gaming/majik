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

        internal override int? OptionalPaymentPoints(Players.Player payer, int times) =>
            payer.LifeTotal - Amount * times > 5 ? 0 : null;

        internal override ICost Bind(CostContext context) => new PayLifeCost(Amount);

        internal override bool CanRepeatForUpkeep => Amount > 0;

        internal override (ValueObjects.ManaCost? Mana, ICost? Other) BindRepeatedUpkeep(CostContext context, int count) =>
            (null, new PayLifeCost(checked(Amount * count)));

        internal override (bool Supported, ValueObjects.ManaCost? Mana) ResolutionPrice() => (Amount > 0, null);

        internal override (string Words, string Source)? ResourcePrice() =>
            ($"Pay {Amount} life", $"new CostDef.Life({Amount})");

        internal override string? RequiredCastWords() => Amount > 0 ? $"pay {CardText.DefinitionLiterals.Number(Amount)} life" : null;

        internal override IAdditionalCost AsAdditionalCost() => new PayLifeAdditionalCost(Amount);

        internal override int PointsGivenUp(Cards.Permanent source) => 1;
    }

    /// <summary>Pay X life as a cast cost: X is announced with the cast and no part of the mana (CR 107.3a, 118.8, 119.4).</summary>
    public sealed record LifeX : CostDef
    {
        internal override ICost Bind(CostContext context) => throw new NotSupportedException("This is a cast cost.");

        internal override string? RequiredCastWords() => "pay X life";

        internal override IAdditionalCost AsAdditionalCost() => new PayXLifeAdditionalCost();
    }

    /// <summary>Pay life equal to the number of colors in the payer's commanders' combined identity (CR 903.4).</summary>
    public sealed record LifeForCommanderIdentity : CostDef
    {
        internal override ICost Bind(CostContext context) => new PayLifeForCommanderIdentityCost();

        internal override int PointsGivenUp(Cards.Permanent source) => 1;
    }
}
