using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>"When [this creature] enters or dies", or "enters or is put into a graveyard from the battlefield": one ability
/// for either event (CR 603.2, 700.4).</summary>
public sealed class EntersOrDiesSelfTriggerFamily() : SelfTriggerFamily<TriggerDef.EntersOrDiesSelf>(
    "trigger.enters-or-dies-self", "When ", "enters or dies", self => new(self), node => node.PrintedReference,
    "CR 603.1", "CR 603.2", "CR 603.6a", "CR 603.6c", "CR 700.4")
{
    private const string Head = "When ";
    private const string Verb = " enters or " + TriggerDef.PutIntoAGraveyard;

    public override TriggerDef.EntersOrDiesSelf? Read(Phrase phrase, IGrammar grammar) =>
        base.Read(phrase, grammar) ?? (ReadSelf(phrase, Head, Verb) is { } self
            ? new TriggerDef.EntersOrDiesSelf(self) { SaysPutIntoAGraveyard = true } : null);

    public override string Render(TriggerDef.EntersOrDiesSelf node, IRenderer renderer) => node.SaysPutIntoAGraveyard
        ? Head + (node.PrintedReference ?? SelfReference.Mark) + Verb : base.Render(node, renderer);
}
