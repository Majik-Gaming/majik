using System.Globalization;
using System.Text.RegularExpressions;
using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>
/// "Creatures you control have total power 8 or greater": the powers of the creatures the player controls, through the layers,
/// add up to at least the number (CR 109.5, 208.1). A power below zero counts as it is (CR 107.1b). The condition of
/// "Activate only if ...", a Case's "To solve" and, when the trigger frame takes one, an intervening "if" (CR 603.4).
/// </summary>
/// <remarks>
/// Reads only this wording of the sum, as the pool prints it: no "attacking creatures", no chosen set of creatures and no
/// "or less". A number below one is not read.
/// </remarks>
public sealed partial class TotalPowerFamily : INodeFamily<ConditionDef.CreaturesYouControlTotalPower>
{
    [GeneratedRegex(@"^Creatures you control have total power (?<value>[1-9][0-9]*) or greater$")]
    private static partial Regex Printed();

    public string Id => "condition.creatures-you-control-total-power";

    public NodeKind Kind => NodeKind.Condition;

    public Type NodeType => typeof(ConditionDef.CreaturesYouControlTotalPower);

    public FamilyInfo Info { get; } = new()
    {
        Rules = ["CR 109.5", "CR 208.1", "CR 107.1b", "CR 602.5b"],
        Item = "Majik-Gaming/majik#6545",
        Form = ProofForm.PerCardGames,
    };

    public ConditionDef.CreaturesYouControlTotalPower? Read(Phrase phrase, IGrammar grammar) =>
        Printed().Match(phrase.Text) is { Success: true } m
        && int.TryParse(m.Groups["value"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var value)
            ? new ConditionDef.CreaturesYouControlTotalPower(value)
            : null;

    public string Render(ConditionDef.CreaturesYouControlTotalPower node, IRenderer renderer) =>
        string.Create(CultureInfo.InvariantCulture, $"Creatures you control have total power {node.AtLeast} or greater");
}
