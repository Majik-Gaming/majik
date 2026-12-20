using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>A single ability watches the bearer's attack and block declarations (CR 508.3a, 509.3a).</summary>
public sealed class AttacksOrBlocksSelfTriggerFamily() : SelfTriggerFamily<TriggerDef.AttacksOrBlocksSelf>(
    "trigger.attacks-or-blocks-self", "Whenever ", "attacks or blocks", self => new(self), node => node.PrintedReference,
    "CR 603.1", "CR 508.3a", "CR 509.3a");
