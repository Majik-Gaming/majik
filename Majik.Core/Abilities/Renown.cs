using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.Zones;

namespace Majik.Core.Abilities;

/// <summary>CR 702.112 and 603.4 — each instance can fire, and the first one to resolve makes the source renowned.</summary>
internal static class Renown
{
    internal const string Keyword = "Renown";

    internal static TriggeredAbility Build(Permanent bearer, Player controller, int value) =>
        Build(bearer, controller, value, restored: null);

    internal static TriggeredAbility Build(Permanent bearer, Player controller, int value, TriggerIdentity? restored) =>
        new(restored, bearer, controller,
            condition: new EventTriggerCondition<CombatDamageDealtEvent>((hit, _) =>
                ReferenceEquals(hit.Source, bearer) && hit.TargetPlayer is not null && hit.Amount > 0),
            effects: [new Effect($"{Keyword} {value}", context => Resolve(context, value))],
            activeZones: [ZoneType.Battlefield],
            interveningIfFor: firing => firing.SourceObject == bearer.Ref
                ? !bearer.IsRenowned
                : !firing.SourceView(bearer).Status.IsRenowned)
        {
            KeywordName = Keyword,
            KeywordValue = value,
            Program = TriggerProgram.OfKeyword(Keyword, value),
        };

    private static ValueTask Resolve(ResolutionContext context, int value)
    {
        if (context.Source is not { } bearer || !context.SourceIsStillThatPermanent(bearer))
            return ValueTask.CompletedTask;

        CountersService.Add(bearer, CounterType.PlusOnePlusOne, value, putBy: context.Controller);
        // CR 609.3: a replacement can prevent the counters without stopping the designation.
        if (context.SourceIsStillThatPermanent(bearer)) bearer.BecomeRenowned();
        return ValueTask.CompletedTask;
    }
}
