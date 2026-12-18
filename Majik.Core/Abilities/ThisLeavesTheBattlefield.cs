using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Zones;

namespace Majik.Core.Abilities;

/// <summary>
/// CR 603.6c, 603.10a, 400.7. "When this leaves the battlefield", for the ability's own source. It holds
/// no game state when used by a frame. The trigger manager stamps the object that left and its controller.
/// </summary>
internal sealed class ThisLeavesTheBattlefield : ICopiableRulesTrigger
{
    /// <summary>CR 700.4. It is put into a graveyard from the battlefield.</summary>
    internal static readonly ThisLeavesTheBattlefield Dies = new(ZoneType.Graveyard);

    /// <summary>CR 603.6c. It leaves the battlefield for any zone: "leaves the battlefield".</summary>
    internal static readonly ThisLeavesTheBattlefield Leaves = new(null);

    private readonly ZoneType? _to;

    private ThisLeavesTheBattlefield(ZoneType? to) => _to = to;

    // The public card overload also serves listeners of another card's death.
    internal ITriggerCondition Watching(ICard card) =>
        Triggers.OnLeavesBattlefield((move, _) => MatchesCard(move, card));

    public Type EventType => typeof(CardMovedEvent);

    ZoneTriggerTiming ITriggerCondition.ZoneTiming => ZoneTriggerTiming.LookBack;

    ZoneTriggerTiming ITriggerCondition.TimingFor(GameEvent e) =>
        e is CardMovedEvent { LeavesBattlefield: true } ? ZoneTriggerTiming.LookBack : ZoneTriggerTiming.Inapplicable;

    public bool Matches(GameEvent e, ITriggeredAbility ability) =>
        e is CardMovedEvent move && MatchesCard(move, ability.Source);

    private bool MatchesCard(CardMovedEvent move, object source) =>
        move.LeavesBattlefield && (_to is null || move.ToZone == _to) && ReferenceEquals(move.DepartedCard, source);
}
