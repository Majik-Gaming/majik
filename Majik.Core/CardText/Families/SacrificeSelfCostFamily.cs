using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>"Sacrifice this creature" as a cost (CR 701.21a). The noun is the card's own: it is read as <see cref="SelfReference.Mark"/>.</summary>
public sealed class SacrificeSelfCostFamily : INodeFamily<CostDef.SacrificeSelf>
{
    public string Id => "cost.sacrifice-self";

    public NodeKind Kind => NodeKind.Cost;

    public Type NodeType => typeof(CostDef.SacrificeSelf);

    public FamilyInfo Info { get; } = new()
    {
        Rules = ["CR 701.21a", "CR 118.3", "CR 113.7a"],
        Item = SliceInfo.Item,
        Form = ProofForm.Scenarios,
    };

    public CostDef.SacrificeSelf? Read(Phrase phrase, IGrammar grammar) =>
        phrase.Text.StartsWith("Sacrifice ", StringComparison.Ordinal)
        && phrase.Text["Sacrifice ".Length..] is var named
        && (named == "it" ? phrase.Referent == Referent.Source : SelfReference.IsWholeReference(named, phrase.Card))
            ? new CostDef.SacrificeSelf(named) : null;

    public string Render(CostDef.SacrificeSelf node, IRenderer renderer) => $"Sacrifice {node.PrintedReference ?? SelfReference.Mark}";
}
