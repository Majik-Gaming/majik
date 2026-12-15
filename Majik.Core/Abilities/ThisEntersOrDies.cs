using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Zones;

namespace Majik.Core.Abilities;

/// <summary>
/// CR 603.6a, 603.6c, 603.10a, 700.4. "When this creature enters or dies", for the ability's own source: it enters the
/// battlefield (read after the move) or it is put into a graveyard from the battlefield (read before it). It holds nothing
/// of a game, so a copy of the game carries the firing, like <see cref="ThisLeavesTheBattlefield"/>.
/// </summary>
internal sealed class ThisEntersOrDies : ICopiableRulesTrigger
{
    internal static readonly ThisEntersOrDies Instance = new();

    private ThisEntersOrDies()
    {
    }

    public Type EventType => typeof(CardMovedEvent);

    ZoneTriggerTiming ITriggerCondition.ZoneTiming => ZoneTriggerTiming.LookBack;

    ZoneTriggerTiming ITriggerCondition.TimingFor(GameEvent e) =>
        e is CardMovedEvent { LeavesBattlefield: true } ? ZoneTriggerTiming.LookBack : ZoneTriggerTiming.Ordinary;

    public bool Matches(GameEvent e, ITriggeredAbility ability) => e is CardMovedEvent move
        && (move.LeavesBattlefield
            ? move.ToZone == ZoneType.Graveyard && ReferenceEquals(move.DepartedCard, ability.Source)
            : move.ToZone == ZoneType.Battlefield && ReferenceEquals(move.ArrivedCard, ability.Source));
}
