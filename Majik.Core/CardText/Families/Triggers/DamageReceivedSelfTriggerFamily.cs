using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>The damage dealt to the source in one event (CR 120.4, 603.2, 400.7).</summary>
public sealed class DamageReceivedSelfTriggerFamily() : SelfTriggerFamily<TriggerDef.DamageReceivedSelf>(
    "trigger.damage-received-self", "Whenever ", "is dealt damage", self => new(self), node => node.PrintedReference,
    "CR 120.4", "CR 603.2", "CR 400.7");
