using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>"Whenever [this creature] enters or attacks": one ability for either event (CR 603.2, 508.3a).</summary>
public sealed class EntersOrAttacksSelfTriggerFamily() : SelfTriggerFamily<TriggerDef.EntersOrAttacksSelf>(
    "trigger.enters-or-attacks-self", "Whenever ", "enters or attacks", self => new(self), node => node.PrintedReference,
    "CR 603.1", "CR 603.2", "CR 508.3a", "CR 508.4");
