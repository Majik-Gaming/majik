using Majik.Core.CardData;
using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>One positive life gain by the firing's controller (CR 119.9, 603.3a). It offers the amount of that gain, never
/// the life total, and names no player, since "you" is the controller already.</summary>
internal sealed class LifeGainRow : WatchedTriggerEventRow<TriggerDef.LifeGain>
{
    internal override string Id => "life-gain";
    internal override IEnumerable<TriggerDef> Examples => [new TriggerDef.LifeGain()];

    internal override TriggerOffer Offers(TriggerDef trigger) => TriggerOffer.Source | TriggerOffer.SourcePermanent
        | TriggerOffer.Once | TriggerOffer.NewToken | TriggerOffer.Amount;

    protected override string SourceIn(TriggerDef.LifeGain trigger, DefinitionSourceWriter writer) =>
        "new TriggerDef.LifeGain()";

    // An instruction that gains life itself would feed the same trigger (CR 119.9, 603.2, 104.4b).
    internal override bool Repeats(TriggerDef trigger, EffectDef effect) => GainsLife(effect);

    private static bool GainsLife(EffectDef effect) =>
        effect is EffectDef.GainLife
        || effect is EffectDef.Sequence sequence && sequence.Steps.Any(GainsLife)
        || effect is EffectDef.Instructions joined && joined.Steps.Any(GainsLife)
        || effect is EffectDef.ExileTargetThenByType byType
            && (GainsLife(byType.IfType) || byType.Otherwise is { } other && GainsLife(other))
        || effect is EffectDef.WhereX bound && GainsLife(bound.Then)
        || effect is EffectDef.InsteadIf choice && (GainsLife(choice.Usually) || GainsLife(choice.Instead))
        || effect is EffectDef.Conditional conditional && GainsLife(conditional.Then)
        || effect is EffectDef.MayPay paid && (paid.Then is { } benefit && GainsLife(benefit)
            || paid.Otherwise is { } consequence && GainsLife(consequence));
}

/// <summary>The unqualified life-gain head. The first gain each turn and gains by other players are separate events.</summary>
public sealed class LifeGainTriggerFamily : INodeFamily<TriggerDef.LifeGain>
{
    private const string Head = "Whenever you gain life";

    public string Id => "trigger.life-gain";
    public NodeKind Kind => NodeKind.Trigger;
    public Type NodeType => typeof(TriggerDef.LifeGain);
    public FamilyInfo Info { get; } = TriggerPhrases.Info("CR 119.9", "CR 603.2", "CR 603.3a", "CR 702.15e");

    public TriggerDef.LifeGain? Read(Phrase phrase, IGrammar grammar) => phrase.Text == Head ? new() : null;

    public string Render(TriggerDef.LifeGain node, IRenderer renderer) => Head;
}
