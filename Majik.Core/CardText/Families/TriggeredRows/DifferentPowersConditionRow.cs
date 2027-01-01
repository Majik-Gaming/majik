using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>"You control three or more creatures with different powers" (CR 208.1).</summary>
public sealed class DifferentPowersConditionFamily : INodeFamily<ConditionDef.YouControlDifferentPowers>
{
    private const string Printed = "You control three or more creatures with different powers";

    public string Id => "condition.different-powers";
    public NodeKind Kind => NodeKind.Condition;
    public Type NodeType => typeof(ConditionDef.YouControlDifferentPowers);
    public FamilyInfo Info { get; } = TriggerPhrases.Info("CR 208.1", "CR 603.4");

    public ConditionDef.YouControlDifferentPowers? Read(Phrase phrase, IGrammar grammar) =>
        phrase.Text == Printed ? new() : null;

    public string Render(ConditionDef.YouControlDifferentPowers node, IRenderer renderer) => Printed;
}

/// <summary>CR 603.4. Coven, asked as the ability would trigger and again as it resolves.</summary>
internal sealed class DifferentPowersConditionRow : TriggerConditionRow
{
    internal override string Id => "different-powers";

    internal override bool Matches(ConditionDef condition) => condition is ConditionDef.YouControlDifferentPowers;
}
