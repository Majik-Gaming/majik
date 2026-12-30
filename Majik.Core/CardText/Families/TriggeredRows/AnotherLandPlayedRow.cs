using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>“When you play another land” follows the special action itself (CR 305.1, 305.4).</summary>
internal sealed class AnotherLandPlayedRow : WatchedTriggerEventRow<TriggerDef.AnotherLandPlayed>
{
    internal override string Id => "another-land-played";
    internal override TriggerOffer Offers(TriggerDef trigger) =>
        TriggerOffer.Source | TriggerOffer.SourcePermanent | TriggerOffer.Once | TriggerOffer.NewToken;
    internal override IEnumerable<TriggerDef> Examples => [new TriggerDef.AnotherLandPlayed()];
    protected override string SourceIn(TriggerDef.AnotherLandPlayed played, DefinitionSourceWriter writer) =>
        "new TriggerDef.AnotherLandPlayed()";
}

public sealed class AnotherLandPlayedTriggerFamily : INodeFamily<TriggerDef.AnotherLandPlayed>
{
    internal const string Printed = "When you play another land";
    public string Id => "trigger.another-land-played";
    public NodeKind Kind => NodeKind.Trigger;
    public Type NodeType => typeof(TriggerDef.AnotherLandPlayed);
    public FamilyInfo Info { get; } = TriggerPhrases.Info("CR 305.1", "CR 305.4", "CR 603.2");
    public TriggerDef.AnotherLandPlayed? Read(Phrase phrase, IGrammar grammar) => phrase.Text == Printed ? new() : null;
    public string Render(TriggerDef.AnotherLandPlayed node, IRenderer renderer) => Printed;
}
