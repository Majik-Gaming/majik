using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>"Whenever [this creature] attacks" (CR 508.3a): declared, not put onto the battlefield attacking
/// (CR 508.4).</summary>
public sealed class AttacksSelfTriggerFamily() : SelfTriggerFamily<TriggerDef.AttacksSelf>(
    "trigger.attacks-self", "Whenever ", "attacks", self => new(self), node => node.PrintedReference,
    "CR 603.1", "CR 508.3a", "CR 508.4");
