using Majik.Core.Cards;
using Majik.Core.Costs;

namespace Majik.Core.Definitions;

public abstract partial record CostDef
{
    /// <summary>"Tap any number of other untapped creatures you control with total power <see cref="Power"/> or greater"
    /// (CR 602.2b, 701.26a): what crew pays (CR 702.122a, with <see cref="Crews"/>) and saddle (CR 702.171a, without). It is
    /// not {T}, so a creature that arrived this turn may be tapped (CR 302.6). On a spell, teamwork has no excluded
    /// source (CR 702.194a). With <see cref="Crews"/>, a creature that
    /// can't crew Vehicles pays none of it.</summary>
    public sealed record TapTotalPower : CostDef
    {
        public TapTotalPower(int power, bool crews = false)
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(power, 1);
            Power = power;
            Crews = crews;
        }

        public int Power { get; }

        public bool Crews { get; }

        internal override ICost Bind(CostContext context) =>
            new TapCreaturesWithTotalPowerCost(context.Permanent, Power, Crews);

        internal override IAdditionalCost AsAdditionalCost() =>
            !Crews ? new TeamworkAdditionalCost(Power) : base.AsAdditionalCost();
    }
}
