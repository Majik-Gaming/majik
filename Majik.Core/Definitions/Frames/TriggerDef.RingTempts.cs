using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Players;

namespace Majik.Core.Definitions;

public abstract partial record TriggerDef
{
    /// <summary>CR 603.2, 701.54a,d. Watch all temptations or only those in which a creature was chosen.</summary>
    public sealed record RingTempts(bool RequiresChoice = false) : TriggerDef
    {
        internal override string Words => RequiresChoice ? "you choose a creature as your Ring-bearer" : "the Ring tempts you";
        internal override Referent Referent => Referent.None;
        internal override ITriggerCondition Bind(ICard source, Player builtFor) => new Watch(this, builtFor);

        private sealed class Watch(RingTempts trigger, Player builtFor) : ICopiableRulesTrigger
        {
            public Type EventType => typeof(RingTemptedEvent);

            public bool Matches(GameEvent occurrence, ITriggeredAbility ability)
            {
                if (occurrence is not RingTemptedEvent completed
                    || completed.Player != Triggers.You(ability, builtFor)) return false;
                if (completed.Chosen is { } chosen && completed.ChosenObject is { } reference)
                {
                    if (ability is TriggeredAbility firing) firing.SetTriggeringObject(chosen, reference);
                    return true;
                }
                return !trigger.RequiresChoice;
            }
        }
    }
}
