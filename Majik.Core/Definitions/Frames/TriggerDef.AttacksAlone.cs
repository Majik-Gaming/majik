using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.CardText.Families;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players;

namespace Majik.Core.Definitions;

public abstract partial record TriggerDef
{
    /// <summary>The sole creature declared in this combat (CR 506.5, 508.3a, 508.4).</summary>
    public sealed record AttacksAlone(ObjectAttacks Subject, bool DirectPlayer = false) : TriggerDef
    {
        internal override Referent Referent => Referent.TriggeringPermanent;

        internal override Players.Agents.CombatForecastRule CombatForecast => Players.Agents.DeclaredGroupValue.Instance;

        internal override string Words => AttacksAloneTriggerFamily.Body(this);

        internal override ITriggerCondition Bind(ICard source, Player builtFor) =>
            new EventTriggerCondition<CreatureAttacksEvent>((attack, ability) =>
            {
                if (attack.DeclaredCount != 1 || DirectPlayer && attack.DefendingPlayerOrPlaneswalker is not Player)
                    return false;
                var you = Triggers.You(ability, builtFor);
                if (!Subject.Matches(attack, ability.Source as Permanent, you)) return false;
                if (ability is TriggeredAbility firing) firing.SetTriggeringObject(attack.Subject);
                return true;
            });
    }
}
