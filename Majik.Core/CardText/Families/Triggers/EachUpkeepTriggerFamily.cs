using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>"At the beginning of each upkeep" (CR 503.1a, 603.2).</summary>
public sealed class EachUpkeepTriggerFamily : INodeFamily<TriggerDef.EachUpkeep>
{
    private const string Printed = "At the beginning of each upkeep";

    public string Id => "trigger.each-upkeep";
    public NodeKind Kind => NodeKind.Trigger;
    public Type NodeType => typeof(TriggerDef.EachUpkeep);
    public FamilyInfo Info { get; } = TriggerPhrases.Info("CR 503.1a", "CR 603.2");

    public TriggerDef.EachUpkeep? Read(Phrase phrase, IGrammar grammar) => phrase.Text == Printed ? new() : null;
    public string Render(TriggerDef.EachUpkeep node, IRenderer renderer) => Printed;
}
