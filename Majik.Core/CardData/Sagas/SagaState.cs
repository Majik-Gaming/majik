using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Services;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;

namespace Majik.Core.CardData.Sagas;

/// <summary>The lore and chapters of a Saga's current battlefield object (CR 715).</summary>
public sealed class SagaState(Permanent source)
{
    internal Permanent Source => source;
    public int LoreCounters => source.Counters.Count(CounterType.Lore);

    public int FinalChapter => FinalChapterOf(source.Abilities);

    // CR 715.2d. A chapter whose effect is not read is still a chapter ability of the Saga.
    internal static int FinalChapterOf(IEnumerable<IAbility> abilities) => abilities.Select(ability => ability switch
    {
        ITriggeredAbility { Condition: SagaChapter chapter } => chapter.Number,
        UnreadSagaChapter unread => unread.Number,
        _ => 0,
    }).DefaultIfEmpty().Max();

    // CR 715.4, 707.10: a chapter copy does not trigger, so it cannot delay the Saga's sacrifice.
    public bool ChapterTriggerOnStack =>
        (source.Controller ?? source.Owner)?.Game?.Services.Triggers.HasUnresolvedAbility(source.Ref,
            static ability => ability.Condition is SagaChapter && ability.Program is not Simulation.TriggerProgram.ChapterProgram { IsCopy: true }) == true;

    public bool ShouldBeSacrificed() =>
        CurrentCharacteristics.HasSubtype(source, CardSubtype.Saga) && FinalChapter is > 0 and var final
        && LoreCounters >= final && !ChapterTriggerOnStack;

    internal static ITriggeredAbility Chapter(Permanent saga, Player owner, int number,
        Func<int, ResolutionContext, ValueTask> resolve, IEnumerable<TargetRequest>? targetRequests = null,
        Simulation.TriggerIdentity? restored = null, Simulation.TriggerProgram? program = null) =>
        new TriggeredAbility(restored, saga, owner, new SagaChapter(number),
            [new Effect($"Saga chapter {number} ({saga.PrintedName})", rc => resolve(number, rc))],
            activeZones: [ZoneType.Battlefield], targetRequests: targetRequests)
        {
            Program = program,
        };
}

/// <summary>CR 715.2b and 702.155a. A chapter sees the actual lore placement.</summary>
internal sealed record SagaChapter(int Number) : ITriggerCondition
{
    public Type EventType => typeof(CounterAddedEvent);

    public bool Matches(GameEvent e, ITriggeredAbility ability) =>
        e is CounterAddedEvent { CounterType: var kind, Target: var saga } put
        && kind == CounterType.Lore && ReferenceEquals(saga, ability.Source)
        && put.Object == saga.Ref && put.Before < Number && put.After >= Number
        && (!ReadAhead.IsRestricted(saga) || put.After == Number);
}
