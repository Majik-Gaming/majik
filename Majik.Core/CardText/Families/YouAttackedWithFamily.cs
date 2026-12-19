using System.Text.RegularExpressions;
using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>
/// "You attacked with three or more creatures this turn" (CR 508.1): the player declared that many different creatures as attackers,
/// in all the combats of the turn together. A creature that attacked in two combats counts once, and one put onto the battlefield
/// attacking was never declared (CR 508.4). The number is a word from two to twenty. "You attacked this turn" and "attacking
/// creatures" are other conditions.
/// </summary>
public sealed partial class YouAttackedWithFamily : INodeFamily<ConditionDef.YouAttackedWithAtLeast>
{
    [GeneratedRegex(@"^You attacked with (?<count>[a-z]+) or more creatures this turn$")]
    private static partial Regex Printed();

    public string Id => "condition.you-attacked-with";

    public NodeKind Kind => NodeKind.Condition;

    public Type NodeType => typeof(ConditionDef.YouAttackedWithAtLeast);

    public FamilyInfo Info { get; } = new()
    {
        Rules = ["CR 508.1", "CR 508.4", "CR 603.4", "CR 602.5b", "CR 608.2c"],
        Item = "Majik-Gaming/majik#5662",
        Form = ProofForm.PerCardGames,
    };

    public ConditionDef.YouAttackedWithAtLeast? Read(Phrase phrase, IGrammar grammar)
    {
        if (Printed().Match(phrase.Text) is not { Success: true } m) return null;
        var count = Array.IndexOf(KeywordActionLineFamily.Words, m.Groups["count"].Value);
        return count >= 2 ? new ConditionDef.YouAttackedWithAtLeast(count) : null;
    }

    public string Render(ConditionDef.YouAttackedWithAtLeast node, IRenderer renderer) =>
        node.Creatures is >= 2 and < 21
            ? $"You attacked with {KeywordActionLineFamily.Words[node.Creatures]} or more creatures this turn"
            : throw new NotSupportedException("A number of creatures that no card prints has no wording.");
}
