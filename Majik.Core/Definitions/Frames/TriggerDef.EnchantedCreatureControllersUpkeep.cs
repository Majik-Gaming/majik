using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.StateMachine;

namespace Majik.Core.Definitions;

public abstract partial record TriggerDef
{
    /// <summary>CR 303.4m, 503.1, 603.3a. The firing names the creature and the player whose upkeep began.</summary>
    public sealed record EnchantedCreatureControllersUpkeep : TriggerDef
    {
        internal override string Words => "beginning of the upkeep of enchanted creature's controller";
        internal override Referent Referent => Referent.TriggeringPermanent;

        internal override ITriggerCondition Bind(ICard source, Player builtFor) =>
            new EventTriggerCondition<StepStartedEvent>(static (step, ability) =>
            {
                if (step.StepType != StepStateType.Upkeep || ability is not TriggeredAbility firing
                    || firing.Source is not Permanent { AttachedTo: { IsPresentOnBattlefield: true } creature }
                    || !ReferenceEquals(creature.Controller, step.Player)) return false;
                firing.SetTriggeringPlayer(step.Player);
                firing.SetTriggeringObject(creature);
                return true;
            });
    }
}
