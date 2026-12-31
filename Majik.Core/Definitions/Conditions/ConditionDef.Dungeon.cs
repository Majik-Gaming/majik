using Majik.Core.Targeting;

namespace Majik.Core.Definitions;

public abstract partial record ConditionDef
{
    /// <summary>The controller has completed at least one dungeon in this game (CR 309.7).</summary>
    public sealed record CompletedDungeon : ConditionDef
    {
        internal override bool AsksOnlyPlayers => true;
        internal override ObjectFilter AsFilter() => ObjectFilter.YouHaveCompletedDungeon;
    }

    /// <summary>The controller currently holds the initiative (CR 727.1).</summary>
    public sealed record HasInitiative : ConditionDef
    {
        internal override bool AsksOnlyPlayers => true;
        internal override ObjectFilter AsFilter() => ObjectFilter.YouHaveTheInitiative;
    }
}
