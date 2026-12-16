using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>"Whenever a land you control enters" (CR 603.6a, 603.2c): once for each land.</summary>
public sealed class LandEntersTriggerFamily : INodeFamily<TriggerDef.LandEntersUnderYourControl>
{
    private const string Words = "Whenever a land you control enters";

    public string Id => "trigger.land-enters";

    public NodeKind Kind => NodeKind.Trigger;

    public Type NodeType => typeof(TriggerDef.LandEntersUnderYourControl);

    public FamilyInfo Info { get; } = TriggerPhrases.Info("CR 603.1", "CR 603.6a", "CR 603.2c", "CR 109.5");

    public TriggerDef.LandEntersUnderYourControl? Read(Phrase phrase, IGrammar grammar) =>
        phrase.Text == Words ? new TriggerDef.LandEntersUnderYourControl() : null;

    public string Render(TriggerDef.LandEntersUnderYourControl node, IRenderer renderer) => Words;
}
