using System.Globalization;
using System.Text.RegularExpressions;
using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>"You attacked with creatures with total power N or greater this combat" (pack tactics, CR 508.3a, 603.4): the
/// declaration that made the firing, not the creatures attacking as the condition is asked.</summary>
public sealed partial class AttackedWithTotalPowerFamily : INodeFamily<ConditionDef.AttackedWithTotalPower>
{
    [GeneratedRegex(@"^You attacked with creatures with total power (?<power>[1-9][0-9]?) or greater this combat$")]
    private static partial Regex Printed();

    public string Id => "condition.attacked-with-total-power";

    public NodeKind Kind => NodeKind.Condition;

    public Type NodeType => typeof(ConditionDef.AttackedWithTotalPower);

    public FamilyInfo Info { get; } = new()
    {
        Rules = ["CR 508.1k", "CR 508.3a", "CR 603.4"],
        Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=348738227",
        Form = ProofForm.PerCardGames,
    };

    public ConditionDef.AttackedWithTotalPower? Read(Phrase phrase, IGrammar grammar) =>
        Printed().Match(phrase.Text) is { Success: true } m
            ? new ConditionDef.AttackedWithTotalPower(int.Parse(m.Groups["power"].Value, CultureInfo.InvariantCulture))
            : null;

    public string Render(ConditionDef.AttackedWithTotalPower node, IRenderer renderer) =>
        $"You attacked with creatures with total power {node.Minimum.ToString(CultureInfo.InvariantCulture)} or greater this combat";
}
