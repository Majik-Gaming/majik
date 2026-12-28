using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

public abstract partial record TriggerDef
{
    /// <summary>One firing for each matching permanent that enters or is declared as an attacker
    /// (CR 603.2c, 603.6a, 508.3a). A permanent put onto the battlefield attacking only enters (CR 508.4).
    /// Each firing holds the event's own permanent and incarnation (CR 400.7, 608.2h).</summary>
    public sealed record WatchedEntersOrAttacks(TriggerPlayer Whose, ObjectFilter What) : TriggerDef
    {
        internal override string Words => (CardText.Families.WatchedEntersOrAttacksTriggerFamily.Subject(this) ?? "a matching permanent")
            + CardText.Families.WatchedEntersOrAttacksTriggerFamily.Verb;
        internal override Referent Referent => Referent.TriggeringPermanent;
        internal override ITriggerCondition Bind(ICard source, Player builtFor) => new EntryOrAttackWatch(this);

        internal bool Watches(Permanent permanent, Permanent? source, Player controller)
        {
            if (!permanent.IsPresentOnBattlefield || permanent.Controller is not { } actual
                || Whose == TriggerPlayer.You && !ReferenceEquals(actual, controller)
                || Whose == TriggerPlayer.AnOpponent && !ContextOpponents.AreOpposed(controller, actual)) return false;
            // Read the settled characteristics for entry and the actual controller for either event (CR 603.6a, 109.5).
            return LiveDefinition.Matches(What,
                new LiveScope(source, controller, source?.ActiveEffects ?? permanent.ActiveEffects) { AtDeclaration = true },
                permanent);
        }
    }

    private sealed class EntryOrAttackWatch(WatchedEntersOrAttacks words) : ICopiableRulesTrigger
    {
        public Type EventType => typeof(GameEvent);

        ZoneTriggerTiming ITriggerCondition.TimingFor(GameEvent occurrence) => occurrence switch
        {
            CardMovedEvent { ToZone: ZoneType.Battlefield, FromZone: not ZoneType.Battlefield } or CreatureAttacksEvent
                => ZoneTriggerTiming.Ordinary,
            _ => ZoneTriggerTiming.Inapplicable,
        };

        public bool Matches(GameEvent occurrence, ITriggeredAbility ability)
        {
            var permanent = occurrence switch
            {
                CardMovedEvent { ToZone: ZoneType.Battlefield, FromZone: not ZoneType.Battlefield, ArrivedCard: Permanent entered } => entered,
                CreatureAttacksEvent attack => attack.Attacker,
                _ => null,
            };
            if (permanent is null || !words.Watches(permanent, ability.Source as Permanent, Triggers.You(ability, ability.Controller)))
                return false;

            if (ability is TriggeredAbility firing) firing.SetTriggeringObject(permanent);
            return true;
        }
    }
}
