using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>"When [this creature] enters or dies": one ability for either event (CR 603.2).</summary>
public sealed class EntersOrDiesSelfTriggerFamily() : SelfTriggerFamily<TriggerDef.EntersOrDiesSelf>(
    "trigger.enters-or-dies-self", "When ", "enters or dies", self => new(self), node => node.PrintedReference,
    "CR 603.1", "CR 603.2", "CR 603.6a", "CR 603.6c");
