using Majik.Core.Targeting;

namespace Majik.Core.Definitions;

public abstract partial record ConditionDef
{
    /// <summary>The controller has gained the city's blessing in this game (CR 702.131c–d).</summary>
    public sealed record CitysBlessing : ConditionDef
    {
        internal override bool AsksOnlyPlayers => true;

        internal override ObjectFilter AsFilter() => ObjectFilter.YouHaveTheCitysBlessing;
    }
}
