using System.Text.RegularExpressions;
using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>"Return a land you control to its owner's hand", "Return three lands you control to their owner's hand": a
/// cost that returns permanents the payer chooses (CR 118.3, 602.2b). The noun is the one <see cref="Costs.PermanentNoun"/>
/// reads, in the number the count takes. "An unblocked attacking Rogue" and "a tapped creature" are other costs.</summary>
public sealed partial class ReturnPermanentsCostFamily : INodeFamily<CostDef.ReturnPermanents>
{
    [GeneratedRegex(@"^Return (?<noun>(?<amount>an?|two|three|four|five|six|seven|eight|nine|ten) [A-Za-z]+(?: [A-Za-z]+)*) you control to (?<whose>its|their) owner's hand$")]
    private static partial Regex Printed();

    public string Id => "cost.return-permanents";

    public NodeKind Kind => NodeKind.Cost;

    public Type NodeType => typeof(CostDef.ReturnPermanents);

    public FamilyInfo Info { get; } = new()
    {
        Rules = ["CR 602.2b", "CR 601.2h", "CR 118.3", "CR 400.3", "CR 108.3"],
        Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=352462659",
        Form = ProofForm.Scenarios,
    };

    public CostDef.ReturnPermanents? Read(Phrase phrase, IGrammar grammar)
    {
        if (!phrase.Text.StartsWith("Return ", StringComparison.Ordinal) || Printed().Match(phrase.Text) is not { Success: true } m)
            return null;
        var amount = m.Groups["amount"].Value;
        var count = amount is "a" or "an" ? 1 : Array.IndexOf(CostDef.TapPermanents.CountWords, amount) + 1;
        var noun = m.Groups["noun"].Value;
        return m.Groups["whose"].Value == (count == 1 ? "its" : "their") && CostDef.ReturnPermanents.Named(count, noun) is not null
            ? new CostDef.ReturnPermanents(count, noun)
            : null;
    }

    public string Render(CostDef.ReturnPermanents node, IRenderer renderer) => "Return " + node.Object;
}
