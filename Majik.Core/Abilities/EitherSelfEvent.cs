using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Keywords;
using Majik.Core.Zones;

namespace Majik.Core.Abilities;

internal enum SelfEvent { Enters, Dies, Attacks, Cast, Leaves }

/// <summary>
/// CR 603.2. One ability watches either of two events of its source. Only a departure needs the
/// before-move snapshot (CR 603.6c, 603.10a). Read the bearer from the firing so the condition
/// holds no game object and is equally valid for a copied permanent or a simulation fork (CR 707).
/// </summary>
internal sealed class EitherSelfEvent(SelfEvent first, SelfEvent second) : ICopiableRulesTrigger
{
    private readonly SelfEvent _first = first;
    private readonly SelfEvent _second = second;

    private bool Watches(SelfEvent kind) => _first == kind || _second == kind;

    // The manager filters by event type before matching. An attack and a move share only GameEvent.
    public Type EventType => Watches(SelfEvent.Attacks) || Watches(SelfEvent.Cast) ? typeof(GameEvent) : typeof(CardMovedEvent);

    ZoneTriggerTiming ITriggerCondition.ZoneTiming =>
        Watches(SelfEvent.Dies) || Watches(SelfEvent.Leaves) ? ZoneTriggerTiming.LookBack : ZoneTriggerTiming.Ordinary;

    ZoneTriggerTiming ITriggerCondition.TimingFor(GameEvent e) => e switch
    {
        CardMovedEvent { LeavesBattlefield: true } when Watches(SelfEvent.Leaves) => ZoneTriggerTiming.LookBack,
        CardMovedEvent { LeavesBattlefield: true, ToZone: ZoneType.Graveyard } when Watches(SelfEvent.Dies)
            => ZoneTriggerTiming.LookBack,
        CardMovedEvent { ToZone: ZoneType.Battlefield } when Watches(SelfEvent.Enters) => ZoneTriggerTiming.Ordinary,
        SpellCastEvent when Watches(SelfEvent.Cast) => ZoneTriggerTiming.Ordinary,
        CreatureAttacksEvent when Watches(SelfEvent.Attacks) => ZoneTriggerTiming.Ordinary,
        _ => ZoneTriggerTiming.Inapplicable,
    };

    public bool Matches(GameEvent e, ITriggeredAbility ability) => e switch
    {
        // CR 603.6a, 700.4, 508.3a. A creature put onto the battlefield attacking only enters (CR 508.4).
        CardMovedEvent { ToZone: ZoneType.Battlefield } move =>
            Watches(SelfEvent.Enters) && ReferenceEquals(move.ArrivedCard, ability.Source),
        CardMovedEvent move => Watches(SelfEvent.Leaves) && ThisLeavesTheBattlefield.Leaves.Matches(move, ability)
            || Watches(SelfEvent.Dies) && ThisLeavesTheBattlefield.Dies.Matches(move, ability),
        SpellCastEvent cast => Watches(SelfEvent.Cast) && ThisSpellCast.Matches(cast, ability, retainCopiableValues: false),
        CreatureAttacksEvent attack => Watches(SelfEvent.Attacks) && ReferenceEquals(attack.Attacker, ability.Source),
        _ => false,
    };
}
