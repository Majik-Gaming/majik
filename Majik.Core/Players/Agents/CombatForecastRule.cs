using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Definitions;

namespace Majik.Core.Players.Agents;

/// <summary>A public combat preview provided by the event's trigger definition.</summary>
internal abstract class CombatForecastRule
{
    internal abstract void Project(Permanent subject, object side, TriggeredAbility trigger, Player actor,
        ref WatchedSubjectMatches matches, ref CombatForecastTally tally);
}
