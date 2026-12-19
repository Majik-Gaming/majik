using System.Globalization;
using System.Text.RegularExpressions;
using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>
/// "An opponent was dealt 7 or more damage this turn" (CR 120.3): one opponent of the player has been dealt that much damage over the
/// turn, from any sources, combat or not, after prevention and replacement. Damage to a creature, planeswalker or battle is no
/// player's. The number is the digits the card prints, from one. "An opponent was dealt damage this turn" (no number) is another
/// condition.
/// </summary>
public sealed partial class OpponentDealtDamageFamily : INodeFamily<ConditionDef.AnOpponentWasDealtDamage>
{
    [GeneratedRegex(@"^An opponent was dealt (?<count>[1-9][0-9]*) or more damage this turn$")]
    private static partial Regex Printed();

    public string Id => "condition.an-opponent-was-dealt-damage";

    public NodeKind Kind => NodeKind.Condition;

    public Type NodeType => typeof(ConditionDef.AnOpponentWasDealtDamage);

    public FamilyInfo Info { get; } = new()
    {
        Rules = ["CR 120.3", "CR 102.3", "CR 603.4", "CR 602.5b", "CR 608.2c", "CR 800.4i"],
        Item = "Majik-Gaming/majik#5662",
        Form = ProofForm.PerCardGames,
    };

    public ConditionDef.AnOpponentWasDealtDamage? Read(Phrase phrase, IGrammar grammar) =>
        Printed().Match(phrase.Text) is { Success: true } m
        && int.TryParse(m.Groups["count"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var count)
            ? new ConditionDef.AnOpponentWasDealtDamage(count)
            : null;

    public string Render(ConditionDef.AnOpponentWasDealtDamage node, IRenderer renderer) =>
        string.Create(CultureInfo.InvariantCulture, $"An opponent was dealt {node.AtLeast} or more damage this turn");
}
