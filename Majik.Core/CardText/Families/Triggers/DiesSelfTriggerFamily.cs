using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>"When [this creature] dies" (CR 603.6c, 603.10a, 700.4).</summary>
public sealed class DiesSelfTriggerFamily() : SelfTriggerFamily<TriggerDef.DiesSelf>(
    "trigger.dies-self", "When ", "dies", self => new(self), node => node.PrintedReference,
    "CR 603.1", "CR 603.6c", "CR 603.10a", "CR 700.4");
