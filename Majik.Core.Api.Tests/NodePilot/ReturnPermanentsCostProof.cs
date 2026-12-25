using Majik.Core.Api.Tests.Families;
using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.NodePilot;

/// <summary>The node proof of "Return [permanents] you control to [their] owner's hand" as a cost.</summary>
public sealed class ReturnPermanentsCostProof : TreeProof<CostDef.ReturnPermanents>
{
    public override string FamilyId => "cost.return-permanents";

    // The pilot's slice holds no such cost, so the pool's cost parts are read here.
    private static readonly Lazy<IReadOnlyList<CostDef.ReturnPermanents>> Printed = new(() =>
    [
        .. FamilyCards.PoolLines().SelectMany(card => card.Lines).Select(line => line.Text)
            .Where(text => text.Contains("Return ", StringComparison.Ordinal) && text.Contains(" owner's hand", StringComparison.Ordinal)
                && text.Contains(':', StringComparison.Ordinal))
            .SelectMany(text => text[..text.IndexOf(':', StringComparison.Ordinal)].Split(", ")).Distinct(StringComparer.Ordinal)
            .Select(part => Majik.Core.CardText.Grammar.Engine.Start()
                .Read<CostDef>(Majik.Core.CardText.NodeKind.Cost, new(part)))
            .OfType<CostDef.ReturnPermanents>().Distinct().OrderBy(cost => cost.Object, StringComparer.Ordinal),
    ]);

    public override IEnumerable<CostDef.ReturnPermanents> PoolReadings => Printed.Value;

    public override ActivatedAbilityDef Wrap(CostDef.ReturnPermanents node) => Ability([node], [], PumpThis);

    public override IEnumerable<CostDef.ReturnPermanents> Mutations(CostDef.ReturnPermanents node)
    {
        // One more of the same noun, and another kind of permanent.
        var noun = node.Noun[(node.Noun.IndexOf(' ', StringComparison.Ordinal) + 1)..];
        var one = node.Count == 1 ? noun : noun.TrimEnd('s');
        if (node.Count < 10) yield return new(node.Count + 1, $"{CostDef.TapPermanents.CountWords[node.Count]} {one}s");
        yield return new(node.Count, node.Count == 1 ? "an enchantment" : $"{CostDef.TapPermanents.CountWords[node.Count - 1]} enchantments");
    }
}
