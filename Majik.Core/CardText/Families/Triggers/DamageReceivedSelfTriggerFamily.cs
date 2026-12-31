using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>One batch of damage involving the source (CR 120.4, 603.2c, 400.7).</summary>
public sealed class DamageReceivedSelfTriggerFamily() : SelfTriggerFamily<TriggerDef.DamageReceivedSelf>(
    "trigger.damage-received-self", "Whenever ", "is dealt damage", self => new(self), node => node.PrintedReference,
    "CR 120.4", "CR 603.2", "CR 400.7")
{
    public override TriggerDef.DamageReceivedSelf? Read(Phrase phrase, IGrammar grammar) =>
        ReadSelf(phrase, "Whenever ", " is dealt combat damage") is { } subject
            ? new(subject, CombatOnly: true) : base.Read(phrase, grammar);

    public override string Render(TriggerDef.DamageReceivedSelf node, IRenderer renderer) =>
        node.CombatOnly ? $"Whenever {node.PrintedReference ?? SelfReference.Mark} {node.Words}" : base.Render(node, renderer);
}
