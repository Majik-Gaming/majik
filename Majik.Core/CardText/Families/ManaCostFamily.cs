using System.Text.RegularExpressions;
using Majik.Core.Definitions;
using Majik.Core.ValueObjects;

namespace Majik.Core.CardText.Families;

/// <summary>A mana cost, as the cost of an activated ability: "{2}{R}", "{X}", "{W/U}", "{0}", "{1}{S}", "{U/P}"
/// (CR 107.4, 118.1, 602.2b).</summary>
public sealed partial class ManaCostFamily : INodeFamily<CostDef.Mana>
{
    [GeneratedRegex(@"^(?:\{(?:\d+|[WUBRGCXS]|[WUBRG]/[WUBRG]|2/[WUBRG]|[WUBRG](?:/[WUBRG])?/P)\})+$")]
    private static partial Regex Symbols();

    public string Id => "cost.mana";

    public NodeKind Kind => NodeKind.Cost;

    public Type NodeType => typeof(CostDef.Mana);

    public FamilyInfo Info { get; } = new()
    {
        Rules = ["CR 107.4", "CR 118.1", "CR 602.2b"],
        Item = SliceInfo.Item,
        Form = ProofForm.Scenarios,
    };

    /// <summary>Whether the words are a mana cost this family reads.</summary>
    internal static bool IsCost(string text) => Symbols().IsMatch(text);

    internal static bool IsFixedCost(string cost)
    {
        if (!IsCost(cost)) return false;
        try
        {
            var parsed = ManaCost.Parse(cost);
            // Colorless and snow are included in Generic. If that bucket or the total
            // wraps, the cost cannot be offered or paid as a fixed mana cost.
            return !parsed.HasX && parsed.Generic >= parsed.Colorless + parsed.Snow && parsed.TotalValue >= 0;
        }
        catch (Exception ex) when (ex is OverflowException or FormatException)
        {
            return false;
        }
    }

    public CostDef.Mana? Read(Phrase phrase, IGrammar grammar) =>
        IsCost(phrase.Text) ? new CostDef.Mana(phrase.Text) : null;

    public string Render(CostDef.Mana node, IRenderer renderer) => node.Cost;
}
