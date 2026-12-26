using System.Text.RegularExpressions;
using Majik.Core.Costs;
using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>"Tap an untapped creature you control", "Tap two untapped artifacts and/or creatures you control": a cost that taps
/// permanents the payer chooses (CR 602.2b, 701.26a). The noun is the one <see cref="PermanentNoun"/> reads, in the number the
/// count takes. A count of X, a total power and a rider on the permanents are other costs and are not read.</summary>
public sealed partial class TapPermanentsCostFamily : INodeFamily<CostDef.TapPermanents>
{
    [GeneratedRegex(@"^Tap (?<amount>an|another|(?:two|three|four|five|six|seven|eight|nine|ten)(?: other)?) untapped (?<noun>[A-Za-z/-]+(?: [A-Za-z/-]+)*) you control$")]
    private static partial Regex Printed();

    public string Id => "cost.tap-permanents";

    public NodeKind Kind => NodeKind.Cost;

    public Type NodeType => typeof(CostDef.TapPermanents);

    public FamilyInfo Info { get; } = new()
    {
        Rules = ["CR 602.2b", "CR 601.2h", "CR 701.26a", "CR 302.6", "CR 107.5"],
        Item = "Majik-Gaming/majik#6325",
        Form = ProofForm.Scenarios,
        Exclusions = [new ScenarioExclusion(Scenario.Replacement, "CR 602.2b, 614.1: tapping a permanent for a cost is paid as the ability is activated; it is an action of the player and no replacement effect modifies it")],
    };

    public CostDef.TapPermanents? Read(Phrase phrase, IGrammar grammar)
    {
        if (!phrase.Text.StartsWith("Tap ", StringComparison.Ordinal) || Printed().Match(phrase.Text) is not { Success: true } m)
            return null;
        var amount = m.Groups["amount"].Value;
        var other = amount == "another" || amount.EndsWith(" other", StringComparison.Ordinal);
        var count = amount is "an" or "another"
            ? 1
            : Array.IndexOf(CostDef.TapPermanents.CountWords, amount.Split(' ')[0]) + 1;
        var noun = m.Groups["noun"].Value;
        return PermanentNoun.Parse(noun) is { } read && read.AgreesWith(count)
            ? new CostDef.TapPermanents(count, noun, other)
            : null;
    }

    public string Render(CostDef.TapPermanents node, IRenderer renderer) => "Tap " + node.Object;
}
