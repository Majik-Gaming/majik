using System.Text.RegularExpressions;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>
/// "You control no other creatures": the player controls no permanent the noun names besides the judged one.
/// </summary>
public sealed partial class YouControlNoneFamily : INodeFamily<ConditionDef.YouControlNone>
{
    [GeneratedRegex(@"^You control no other (?<noun>[A-Za-z]+)s$")]
    private static partial Regex Printed();

    public string Id => "condition.you-control-none";

    public NodeKind Kind => NodeKind.Condition;

    public Type NodeType => typeof(ConditionDef.YouControlNone);

    public FamilyInfo Info { get; } = new()
    {
        Rules = ["CR 109.5", "CR 604.1"],
        Item = ConditionPhrases.Item,
        Form = ProofForm.PerCardGames,
    };

    public ConditionDef.YouControlNone? Read(Phrase phrase, IGrammar grammar)
    {
        if (Printed().Match(phrase.Text) is not { Success: true } m) return null;
        return grammar.Read<ObjectFilter>(NodeKind.Filter, phrase with { Text = $"another {m.Groups["noun"].Value}" }) is { } filter
            ? new ConditionDef.YouControlNone(filter)
            : null;
    }

    public string Render(ConditionDef.YouControlNone node, IRenderer renderer)
    {
        var another = renderer.Render(NodeKind.Filter, node.Filter);
        return $"You control no other {another["another ".Length..]}s";
    }
}
