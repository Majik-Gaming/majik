using Majik.Core.Definitions;
using Majik.Core.StateMachine;

namespace Majik.Core.CardText.Families;

/// <summary>"When [this permanent] enters during the declare attackers step" (CR 603.2, 603.6a, 508).</summary>
public sealed class EntersDuringStepTriggerFamily() : SelfTriggerFamily<TriggerDef.EntersSelfDuringStep>(
    "trigger.enters-during-step", "When ", "enters during the declare attackers step",
    self => new(StepStateType.DeclareAttackers, self), node => node.PrintedReference, "CR 603.2", "CR 603.6a", "CR 201.5");
