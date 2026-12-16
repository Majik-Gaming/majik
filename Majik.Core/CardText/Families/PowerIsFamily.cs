using System.Text.RegularExpressions;
using Majik.Core.Definitions;
using System.Globalization;

namespace Majik.Core.CardText.Families;

/// <summary>
/// "Its power is 6 or greater", "her power is 1 or less": the judged creature's power, through the layers.
/// </summary>
public sealed partial class PowerIsFamily : INodeFamily<ConditionDef.PowerIs>
{
    [GeneratedRegex(@"^(?<whose>Its|Her|His) power is (?<value>0|[1-9][0-9]*) or (?<direction>greater|less)$")]
    private static partial Regex Printed();

    public string Id => "condition.power-is";

    public NodeKind Kind => NodeKind.Condition;

    public Type NodeType => typeof(ConditionDef.PowerIs);

    public FamilyInfo Info { get; } = new()
    {
        Rules = ["CR 208.1", "CR 613.4"],
        Item = ConditionPhrases.Item,
        Form = ProofForm.PerCardGames,
    };

    public ConditionDef.PowerIs? Read(Phrase phrase, IGrammar grammar) =>
        Printed().Match(phrase.Text) is { Success: true } m
        && int.TryParse(m.Groups["value"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var value)
            ? new ConditionDef.PowerIs(m.Groups["whose"].Value, value, m.Groups["direction"].Value == "greater")
            : null;

    public string Render(ConditionDef.PowerIs node, IRenderer renderer) =>
        $"{node.Whose} power is {node.Value.ToString(CultureInfo.InvariantCulture)} or {(node.AtLeast ? "greater" : "less")}";
}
