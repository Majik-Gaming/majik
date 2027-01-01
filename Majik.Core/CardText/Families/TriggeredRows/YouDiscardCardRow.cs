using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

internal sealed class YouDiscardCardRow : WatchedTriggerEventRow<TriggerDef.YouDiscardCard>
{
    internal override string Id => "you-discard-card";
    internal override bool ReservesRecords => true;
    internal override IEnumerable<TriggerDef> Examples => [new TriggerDef.YouDiscardCard()];
    internal override TriggerOffer Offers(TriggerDef trigger) => TriggerOffer.Source | TriggerOffer.SourcePermanent
        | TriggerOffer.NewToken | TriggerOffer.Once | TriggerOffer.DiscardedCard;

    // CR 603.2, 701.9a: another discard by the controller fires this same trigger.
    internal override bool Repeats(TriggerDef trigger, EffectDef effect) => Discards(effect);

    private static bool Discards(EffectDef effect) => effect is EffectDef.Discard or EffectDef.DrawIfYouDoDiscard
        or EffectDef.DiscardThenDraw or EffectDef.DiscardThenDrawThatMany or EffectDef.OptionalDiscardDraw
        or EffectDef.PlayersDiscard { Who: Drawers.You or Drawers.Each { Group: DamagedPlayers.Each } }
        or EffectDef.KeywordAction { Action: KeywordActionKind.Connive }
        || effect is EffectDef.Sequence sequence && sequence.Steps.Any(Discards)
        || effect is EffectDef.Instructions joined && joined.Steps.Any(Discards)
        || effect is EffectDef.WhenYouDo { Action: EffectDef.Discard };

    protected override string SourceIn(TriggerDef.YouDiscardCard trigger, DefinitionSourceWriter writer) =>
        "new TriggerDef.YouDiscardCard()";
}

public sealed class YouDiscardCardTriggerFamily : INodeFamily<TriggerDef.YouDiscardCard>
{
    private const string Head = "Whenever you discard a card";
    public string Id => "trigger.you-discard-card";
    public NodeKind Kind => NodeKind.Trigger;
    public Type NodeType => typeof(TriggerDef.YouDiscardCard);
    public FamilyInfo Info { get; } = TriggerPhrases.Info("CR 603.2c", "CR 701.9a");
    public TriggerDef.YouDiscardCard? Read(Phrase phrase, IGrammar grammar) => phrase.Text == Head ? new() : null;
    public string Render(TriggerDef.YouDiscardCard node, IRenderer renderer) => Head;
}
