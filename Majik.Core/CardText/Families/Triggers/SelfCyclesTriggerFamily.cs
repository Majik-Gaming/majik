using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>The self-cycle head (CR 702.29c), including its fixed "this card" reference.</summary>
public sealed class SelfCyclesTriggerFamily : INodeFamily<TriggerDef.SelfCycles>
{
    internal const string Head = "When you cycle this card";

    public string Id => "trigger.self-cycles";
    public NodeKind Kind => NodeKind.Trigger;
    public Type NodeType => typeof(TriggerDef.SelfCycles);
    public FamilyInfo Info { get; } = TriggerPhrases.Info("CR 603.2", "CR 603.3a", "CR 702.29c", "CR 702.29e");

    public TriggerDef.SelfCycles? Read(Phrase phrase, IGrammar grammar) => phrase.Text == Head ? new() : null;

    public string Render(TriggerDef.SelfCycles node, IRenderer renderer) => Head;
}
