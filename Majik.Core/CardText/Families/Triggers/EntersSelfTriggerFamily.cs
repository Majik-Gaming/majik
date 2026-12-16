using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>"When [this permanent] enters" (CR 603.6a).</summary>
public sealed class EntersSelfTriggerFamily() : SelfTriggerFamily<TriggerDef.EntersSelf>(
    "trigger.enters-self", "When ", "enters", self => new(self), node => node.PrintedReference, "CR 603.1", "CR 603.6a", "CR 201.5");
