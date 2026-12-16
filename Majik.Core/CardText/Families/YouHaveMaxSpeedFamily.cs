using System.Text.RegularExpressions;
using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>
/// "You have max speed" (CR 702.179e).
/// </summary>
public sealed class YouHaveMaxSpeedFamily : INodeFamily<ConditionDef.MaxSpeed>
{
    public string Id => "condition.max-speed";

    public NodeKind Kind => NodeKind.Condition;

    public Type NodeType => typeof(ConditionDef.MaxSpeed);

    public FamilyInfo Info { get; } = new()
    {
        Rules = ["CR 702.179e"],
        Item = ConditionPhrases.Item,
        Form = ProofForm.PerCardGames,
    };

    public ConditionDef.MaxSpeed? Read(Phrase phrase, IGrammar grammar) =>
        phrase.Text == Printed ? new ConditionDef.MaxSpeed() : null;

    public string Render(ConditionDef.MaxSpeed node, IRenderer renderer) => Printed;

    private const string Printed = "You have max speed";
}
