using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

public abstract partial record TriggerDef
{
    /// <summary>One ability watches matching arrivals and deaths. Entries use the settled board, deaths use the
    /// board before the move (CR 603.6a, 603.10a, 700.4).</summary>
    public sealed record WatchedEntersOrDies(TriggerPlayer Whose, ObjectFilter What, bool Another) : TriggerDef
    {
        internal override string Words => CardText.Families.WatchedEntersOrDiesTriggerFamily.HeadOf(this);

        internal override ITriggerCondition Bind(ICard source, Player builtFor) =>
            new EntryOrDeathWatch(new ObjectEnters(Whose, What, Another).Bind(source, builtFor),
                new ObjectLeaves(Whose, What, DepartureEvent.Dies, Another).Bind(source, builtFor));
    }

    private sealed class EntryOrDeathWatch(ITriggerCondition entry, ITriggerCondition death) : ICopiableRulesTrigger
    {
        public Type EventType => typeof(CardMovedEvent);
        ZoneTriggerTiming ITriggerCondition.ZoneTiming => ZoneTriggerTiming.LookBack;

        ZoneTriggerTiming ITriggerCondition.TimingFor(GameEvent occurrence) => occurrence switch
        {
            CardMovedEvent { ToZone: ZoneType.Graveyard, LeavesBattlefield: true } => ZoneTriggerTiming.LookBack,
            CardMovedEvent { ToZone: ZoneType.Battlefield } => ZoneTriggerTiming.Ordinary,
            _ => ZoneTriggerTiming.Inapplicable,
        };

        public bool Matches(GameEvent occurrence, ITriggeredAbility ability) =>
            occurrence is CardMovedEvent { ToZone: ZoneType.Battlefield }
                ? entry.Matches(occurrence, ability)
                : death.Matches(occurrence, ability);
    }
}
