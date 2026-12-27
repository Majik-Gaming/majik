using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.Simulation;

namespace Majik.Core.Keywords;

/// <summary>CR 702.157b. The entry trigger for one linked squad cost.</summary>
internal static class SquadAbility
{
    internal static TriggeredAbility Build(Permanent bearer, Player controller, SquadInstance instance,
        TriggerIdentity? restored) =>
        LinkedEntryCopies.Build(bearer, controller, PrintedSquadDef.NameOfKeyword,
            $"{bearer.Name}: Squad — create token copies", new TriggerProgram.SquadProgram(instance), restored,
            (source, reference) => source.SquadPaidOn(reference, instance));
}
