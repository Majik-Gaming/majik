using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Simulation;
using Majik.Core.Tokens;
using Majik.Core.Zones;

namespace Majik.Core.Keywords;

/// <summary>CR 603.4, 608.2h, 701.7. A linked cast payment creates one batch from the exact entrant.</summary>
internal static class LinkedEntryCopies
{
    internal static TriggeredAbility Build(Permanent bearer, Player controller, string keyword, string description,
        TriggerProgram program, TriggerIdentity? restored, Func<Card, ObjectRef?, int> copyCount,
        CopyExceptions? exceptions = null) =>
        new(restored, bearer, controller, Triggers.OnEnterBattlefieldSelf(bearer),
            [new Effect(description, async rc =>
            {
                var source = rc.Source ?? bearer;
                if (source is not Card entrant) return;
                await TokenFactory.CreateCopiesAsync(source, rc.You(source), rc, copyCount(entrant, rc.SourceObject),
                    except: exceptions, sourceObject: rc.SourceObject).ConfigureAwait(false);
            })],
            activeZones: [ZoneType.Battlefield],
            interveningIfFor: firing => firing.Source is Card source && copyCount(source, firing.SourceObject) > 0)
        {
            KeywordName = keyword,
            Program = program,
        };
}
