using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>"When [this permanent] enters" (CR 603.6a).</summary>
public sealed class EntersSelfTriggerFamily() : SelfTriggerFamily<TriggerDef.EntersSelf>(
    "trigger.enters-self", "When ", "enters", self => new(self), node => node.PrintedReference, "CR 603.1", "CR 603.6a", "CR 201.5")
{
    public override TriggerDef.EntersSelf? Read(Phrase phrase, IGrammar grammar) =>
        ReadSelf(phrase, "When ", " enters untapped") is { } self ? new(self, Untapped: true)
        : base.Read(phrase, grammar);

    public override string Render(TriggerDef.EntersSelf node, IRenderer renderer) =>
        base.Render(node, renderer) + (node.Untapped ? " untapped" : "");
}
