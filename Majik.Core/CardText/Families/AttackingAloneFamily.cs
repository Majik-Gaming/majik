using System.Text.RegularExpressions;
using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>
/// "It's attacking alone": the judged creature is attacking and no other creature is (CR 506.5).
/// </summary>
public sealed class AttackingAloneFamily : INodeFamily<ConditionDef.AttackingAlone>
{
    public string Id => "condition.attacking-alone";

    public NodeKind Kind => NodeKind.Condition;

    public Type NodeType => typeof(ConditionDef.AttackingAlone);

    public FamilyInfo Info { get; } = new()
    {
        Rules = ["CR 506.5"],
        Item = ConditionPhrases.Item,
        Form = ProofForm.PerCardGames,
    };

    public ConditionDef.AttackingAlone? Read(Phrase phrase, IGrammar grammar) =>
        phrase.Text == Printed ? new ConditionDef.AttackingAlone() : null;

    public string Render(ConditionDef.AttackingAlone node, IRenderer renderer) => Printed;

    private const string Printed = "It's attacking alone";
}
