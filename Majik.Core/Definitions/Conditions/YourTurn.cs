using Majik.Core.Targeting;

namespace Majik.Core.Definitions;

public abstract partial record ConditionDef
{
    /// <summary>CR 102.1, 109.5. The controller is the current turn's active player.</summary>
    internal sealed record YourTurn : ConditionDef
    {
        internal override bool AsksOnlyPlayers => true;
        internal override ObjectFilter AsFilter() => new ObjectFilter.InYourTurn();
    }
}
