using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>"At the beginning of each combat" (CR 507.2, 603.2).</summary>
public sealed class EachCombatTriggerFamily : INodeFamily<TriggerDef.EachCombat>
{
    private const string Printed = "At the beginning of each combat";

    public string Id => "trigger.each-combat";
    public NodeKind Kind => NodeKind.Trigger;
    public Type NodeType => typeof(TriggerDef.EachCombat);
    public FamilyInfo Info { get; } = TriggerPhrases.Info("CR 507.2", "CR 603.2");

    public TriggerDef.EachCombat? Read(Phrase phrase, IGrammar grammar) => phrase.Text == Printed ? new() : null;

    public string Render(TriggerDef.EachCombat node, IRenderer renderer) => Printed;
}
