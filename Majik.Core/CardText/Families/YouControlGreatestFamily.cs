using Majik.Core.Cards.Types;
using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>"You control the artifact with the greatest mana value or tied for the greatest mana value". Only the pair a game
/// plays is read; the other pairs of <see cref="ConditionDef.YouControlGreatest"/> print no condition line of the pool.</summary>
public sealed class YouControlGreatestFamily : INodeFamily<ConditionDef.YouControlGreatest>
{
    private static readonly ConditionDef.YouControlGreatest Read_ = new(CardType.Artifact, GreatestMeasure.ManaValue);
    private static readonly string Printed = Words(Read_);

    public string Id => "condition.you-control-greatest";

    public NodeKind Kind => NodeKind.Condition;

    public Type NodeType => typeof(ConditionDef.YouControlGreatest);

    public FamilyInfo Info { get; } = new()
    {
        Rules = ["CR 202.3", "CR 603.4"],
        Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=352984695",
        Form = ProofForm.PerCardGames,
    };

    public ConditionDef.YouControlGreatest? Read(Phrase phrase, IGrammar grammar) => phrase.Text == Printed ? Read_ : null;

    public string Render(ConditionDef.YouControlGreatest node, IRenderer renderer) => Words(node);

    private static string Words(ConditionDef.YouControlGreatest node)
    {
        var measure = node.By == GreatestMeasure.ManaValue ? "mana value" : node.By.ToString().ToLowerInvariant();
        return $"You control the {node.Of.ToString().ToLowerInvariant()} with the greatest {measure} or tied for the greatest {measure}";
    }
}
