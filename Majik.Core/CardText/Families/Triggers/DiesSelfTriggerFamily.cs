using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>"When [this creature] dies", or "is put into a graveyard from the battlefield", the same event (CR 603.6c,
/// 603.10a, 700.4).</summary>
public sealed class DiesSelfTriggerFamily() : SelfTriggerFamily<TriggerDef.DiesSelf>(
    "trigger.dies-self", "When ", "dies", self => new(self), node => node.PrintedReference,
    "CR 603.1", "CR 603.6c", "CR 603.10a", "CR 700.4")
{
    private const string Long = "When ";
    private const string Verb = " " + TriggerDef.PutIntoAGraveyard;

    public override TriggerDef.DiesSelf? Read(Phrase phrase, IGrammar grammar) =>
        base.Read(phrase, grammar) ?? (ReadSelf(phrase, Long, Verb) is { } self
            ? new TriggerDef.DiesSelf(self) { SaysPutIntoAGraveyard = true } : null);

    public override string Render(TriggerDef.DiesSelf node, IRenderer renderer) => node.SaysPutIntoAGraveyard
        ? Long + (node.PrintedReference ?? SelfReference.Mark) + Verb : base.Render(node, renderer);
}
