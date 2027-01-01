namespace Majik.Core.Players.Agents.BotPolicies;

/// <summary>Both bots hold a permanent with cumulative upkeep whose first price they couldn't pay without it.</summary>
internal sealed class HoldUnfedUpkeep() : CastHold(142, 142)
{
    internal override bool Holds(ref CastHoldQuestion cast) => CumulativeUpkeepPolicy.CannotBeKept(cast.Game, cast.Card);
}
