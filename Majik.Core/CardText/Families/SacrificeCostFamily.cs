using System.Text.RegularExpressions;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>"Sacrifice a creature", "Sacrifice another artifact", "Sacrifice two other creatures": sacrifice permanents you
/// control that the noun phrase picks (CR 701.21a). The phrase for one is read by the filter family; for several it is the
/// plural <see cref="PermanentNoun"/> reads. The cost keeps it as printed.</summary>
public sealed partial class SacrificeCostFamily : INodeFamily<CostDef.Sacrifice>
{
    [GeneratedRegex(@"^Sacrifice (?<noun>(?:an?|another) .+)$")]
    private static partial Regex Printed();

    [GeneratedRegex(@"^Sacrifice (?<noun>(?<amount>two|three|four|five|six|seven|eight|nine|ten) (?<other>other )?(?<plural>[A-Za-z/]+(?: [A-Za-z/]+)*))$")]
    private static partial Regex Several();

    public string Id => "cost.sacrifice";

    public NodeKind Kind => NodeKind.Cost;

    public Type NodeType => typeof(CostDef.Sacrifice);

    public FamilyInfo Info { get; } = new()
    {
        Rules = ["CR 701.21a", "CR 118.3", "CR 109.4"],
        Item = SliceInfo.Item,
        Form = ProofForm.Scenarios,
    };

    public CostDef.Sacrifice? Read(Phrase phrase, IGrammar grammar)
    {
        if (Several().Match(phrase.Text) is { Success: true } several) return SeveralOf(several);
        if (Printed().Match(phrase.Text) is not { Success: true } m) return null;
        var noun = m.Groups["noun"].Value;
        return grammar.Read<ObjectFilter>(NodeKind.Filter, phrase with { Text = noun }) is { } filter
            ? new CostDef.Sacrifice(filter, 1, noun)
            : null;
    }

    // CR 118.3 — as many different permanents as the words count.
    private static CostDef.Sacrifice? SeveralOf(Match match)
    {
        var count = Array.IndexOf(CostDef.TapPermanents.CountWords, match.Groups["amount"].Value) + 1;
        if (PermanentNoun.Parse(match.Groups["plural"].Value) is not { } noun || !noun.AgreesWith(count)) return null;
        var filter = match.Groups["other"].Success ? noun.ToFilter() & ObjectFilter.Other : noun.ToFilter();
        return new CostDef.Sacrifice(filter, count, match.Groups["noun"].Value);
    }

    public string Render(CostDef.Sacrifice node, IRenderer renderer)
    {
        if (node.Count == 1) return $"Sacrifice {renderer.Render(NodeKind.Filter, node.Filter)}";
        // The phrase is printed only when it still says the record's count and filter.
        var printed = "Sacrifice " + node.Noun;
        return Several().Match(printed) is { Success: true } match && SeveralOf(match) is { } read
            && read.Count == node.Count && read.Filter == node.Filter && node.Group is null
            ? printed
            : throw new InvalidOperationException($"{Id} does not write {node}.");
    }
}
