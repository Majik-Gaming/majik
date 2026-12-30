using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

internal sealed class YourSecondMainPhaseRow : WatchedTriggerEventRow<TriggerDef.YourSecondMainPhase>
{
    internal override string Id => "your-second-main-phase";
    internal override bool ReservesRecords => true;
    internal override IEnumerable<TriggerDef> Examples => [new TriggerDef.YourSecondMainPhase()];
    internal override TriggerOffer Offers(TriggerDef trigger) =>
        TriggerOffer.Source | TriggerOffer.SourcePermanent | TriggerOffer.NewToken | TriggerOffer.Once;
    protected override string SourceIn(TriggerDef.YourSecondMainPhase trigger, DefinitionSourceWriter writer) =>
        "new TriggerDef.YourSecondMainPhase()";
}

public sealed class YourSecondMainPhaseTriggerFamily : INodeFamily<TriggerDef.YourSecondMainPhase>
{
    private const string Head = "At the beginning of your second main phase";
    public string Id => "trigger.your-second-main-phase";
    public NodeKind Kind => NodeKind.Trigger;
    public Type NodeType => typeof(TriggerDef.YourSecondMainPhase);
    public FamilyInfo Info { get; } = TriggerPhrases.Info("CR 505.1a", "CR 505.1b", "CR 603.2");
    public TriggerDef.YourSecondMainPhase? Read(Phrase phrase, IGrammar grammar) => phrase.Text == Head ? new() : null;
    public string Render(TriggerDef.YourSecondMainPhase node, IRenderer renderer) => Head;
}
