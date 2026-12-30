using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>"Whenever this creature attacks for the first time each turn" (CR 508.3a, 508.4).</summary>
public sealed class FirstAttacksSelfTriggerFamily() : SelfTriggerFamily<TriggerDef.FirstAttacksSelf>(
    "trigger.first-attacks-self", "Whenever ", "attacks for the first time each turn", self => new(self),
    node => node.PrintedReference, "CR 603.1", "CR 508.3a", "CR 508.4");
