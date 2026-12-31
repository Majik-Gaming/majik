using Majik.Core.CardData;
using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>One positive gain by the firing's controller or an opponent (CR 119.9, 603.3a). It offers the actual
/// gain and names the player when the head refers to an opponent.</summary>
internal sealed class LifeGainRow : WatchedTriggerEventRow<TriggerDef.LifeGain>
{
    internal override string Id => "life-gain";
    internal override IEnumerable<TriggerDef> Examples => [new TriggerDef.LifeGain(), new TriggerDef.LifeGain(TriggerPlayer.AnOpponent)];

    internal override TriggerOffer Offers(TriggerDef trigger) => TriggerOffer.Source | TriggerOffer.SourcePermanent
        | TriggerOffer.Once | TriggerOffer.NewToken | TriggerOffer.LifeGainAmount
        | (trigger.Referent == Referent.TriggeringPlayer ? TriggerOffer.Player : TriggerOffer.None);

    protected override string SourceIn(TriggerDef.LifeGain trigger, DefinitionSourceWriter writer) =>
        trigger.Who == TriggerPlayer.You ? "new TriggerDef.LifeGain()" : "new TriggerDef.LifeGain(TriggerPlayer.AnOpponent)";

    // An instruction that gains life itself would feed the same trigger (CR 119.9, 603.2, 104.4b).
    internal override bool Repeats(TriggerDef trigger, EffectDef effect) => GainsLife(effect);

    private static bool GainsLife(EffectDef effect) =>
        effect is EffectDef.GainLife
        || effect is EffectDef.Sequence sequence && sequence.Steps.Any(GainsLife)
        || effect is EffectDef.Instructions joined && joined.Steps.Any(GainsLife)
        || effect is EffectDef.ExileTargetThenByType byType
            && (GainsLife(byType.IfType) || byType.Otherwise is { } other && GainsLife(other))
        || effect is EffectDef.RevealTopIf { MayLook: true, SharesCreatureType: true } kinship && GainsLife(kinship.Then)
        || effect is EffectDef.WhereX bound && GainsLife(bound.Then)
        || effect is EffectDef.InsteadIf choice && (GainsLife(choice.Usually) || GainsLife(choice.Instead))
        || effect is EffectDef.Conditional conditional && GainsLife(conditional.Then)
        || effect is EffectDef.MayPay paid && (paid.Then is { } benefit && GainsLife(benefit)
            || paid.Otherwise is { } consequence && GainsLife(consequence));
}

/// <summary>The unqualified life-gain heads, for the controller and for an opponent.</summary>
public sealed class LifeGainTriggerFamily : INodeFamily<TriggerDef.LifeGain>
{
    private const string Whenever = "Whenever ";

    public string Id => "trigger.life-gain";
    public NodeKind Kind => NodeKind.Trigger;
    public Type NodeType => typeof(TriggerDef.LifeGain);
    public FamilyInfo Info { get; } = TriggerPhrases.Info("CR 119.9", "CR 603.2", "CR 603.3a", "CR 702.15e");

    public TriggerDef.LifeGain? Read(Phrase phrase, IGrammar grammar) => phrase.Text switch
    {
        Whenever + "you gain life" => new(),
        Whenever + "an opponent gains life" => new(TriggerPlayer.AnOpponent),
        _ => null,
    };

    public string Render(TriggerDef.LifeGain node, IRenderer renderer) => Whenever + node.Words;
}
