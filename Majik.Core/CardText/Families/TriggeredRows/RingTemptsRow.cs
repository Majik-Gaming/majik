using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

internal sealed class RingTemptsRow : WatchedTriggerEventRow<TriggerDef.RingTempts>
{
    internal override string Id => "ring-tempts";
    internal override IEnumerable<TriggerDef> Examples => [new TriggerDef.RingTempts(), new TriggerDef.RingTempts(true)];

    internal override TriggerOffer Offers(TriggerDef trigger) =>
        TriggerOffer.Source | TriggerOffer.SourcePermanent | TriggerOffer.Once | TriggerOffer.NewToken | TriggerOffer.RingChoice;

    protected override string SourceIn(TriggerDef.RingTempts trigger, DefinitionSourceWriter writer) =>
        trigger.RequiresChoice ? "new TriggerDef.RingTempts(RequiresChoice: true)" : "new TriggerDef.RingTempts()";

    // A temptation, including one in a sequence, can cause the same trigger again (CR 603.2, 701.54d).
    internal override bool Repeats(TriggerDef trigger, EffectDef effect) =>
        effect is EffectDef.KeywordAction { Action: KeywordActionKind.Tempt } || effect.InnerEffects.Any(step => Repeats(trigger, step));
}

public sealed class RingTemptsTriggerFamily : INodeFamily<TriggerDef.RingTempts>
{
    public string Id => "trigger.ring-tempts";
    public NodeKind Kind => NodeKind.Trigger;
    public Type NodeType => typeof(TriggerDef.RingTempts);
    public FamilyInfo Info { get; } = TriggerPhrases.Info("CR 603.2", "CR 701.54a", "CR 701.54d");

    public TriggerDef.RingTempts? Read(Phrase phrase, IGrammar grammar) => phrase.Text switch
    {
        "Whenever the Ring tempts you" => new(),
        "Whenever you choose a creature as your Ring-bearer" => new(RequiresChoice: true),
        _ => null,
    };

    public string Render(TriggerDef.RingTempts node, IRenderer renderer) => "Whenever " + node.Words;
}
