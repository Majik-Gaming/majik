using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>"You're the monarch" (CR 726). The same words about the defending player are read by the family that wraps
/// them.</summary>
public sealed class YouAreTheMonarchFamily : INodeFamily<ConditionDef.YouAreTheMonarch>
{
    private const string Printed = "You're the monarch";

    public string Id => "condition.you-are-the-monarch";

    public NodeKind Kind => NodeKind.Condition;

    public Type NodeType => typeof(ConditionDef.YouAreTheMonarch);

    public FamilyInfo Info { get; } = new()
    {
        Rules = ["CR 726.1"],
        Item = ConditionPhrases.AttackItem,
        Form = ProofForm.PerCardGames,
    };

    public ConditionDef.YouAreTheMonarch? Read(Phrase phrase, IGrammar grammar) =>
        phrase.Text == Printed ? new ConditionDef.YouAreTheMonarch() : null;

    public string Render(ConditionDef.YouAreTheMonarch node, IRenderer renderer) => Printed;
}
