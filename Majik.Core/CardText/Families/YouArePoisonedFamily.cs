using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>"You're poisoned": a player with one or more poison counters (CR 122.1f). The same words about the defending
/// player are read by the family that wraps them.</summary>
public sealed class YouArePoisonedFamily : INodeFamily<ConditionDef.YouArePoisoned>
{
    private const string Printed = "You're poisoned";

    public string Id => "condition.you-are-poisoned";

    public NodeKind Kind => NodeKind.Condition;

    public Type NodeType => typeof(ConditionDef.YouArePoisoned);

    public FamilyInfo Info { get; } = new()
    {
        Rules = ["CR 122.1f"],
        Item = ConditionPhrases.AttackItem,
        Form = ProofForm.PerCardGames,
    };

    public ConditionDef.YouArePoisoned? Read(Phrase phrase, IGrammar grammar) =>
        phrase.Text == Printed ? new ConditionDef.YouArePoisoned() : null;

    public string Render(ConditionDef.YouArePoisoned node, IRenderer renderer) => Printed;
}
