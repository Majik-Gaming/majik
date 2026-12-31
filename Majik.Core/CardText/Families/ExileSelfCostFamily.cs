using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>"Exile this artifact" as a cost (CR 118.3, 602.2b). The noun is the card's own: it is read as
/// <see cref="SelfReference.Mark"/>.</summary>
public sealed class ExileSelfCostFamily : INodeFamily<CostDef.ExileSelf>
{
    private const string Graveyard = " from your graveyard";

    public string Id => "cost.exile-self";

    public NodeKind Kind => NodeKind.Cost;

    public Type NodeType => typeof(CostDef.ExileSelf);

    public FamilyInfo Info { get; } = new()
    {
        Rules = ["CR 118.3", "CR 602.2b", "CR 406.1"],
        Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=362016589",
        Form = ProofForm.Scenarios,
    };

    public CostDef.ExileSelf? Read(Phrase phrase, IGrammar grammar)
    {
        if (!phrase.Text.StartsWith("Exile ", StringComparison.Ordinal)) return null;
        var named = phrase.Text["Exile ".Length..];
        return named == CostDef.ExileSelf.FromGraveyard.PrintedReference + Graveyard ? CostDef.ExileSelf.FromGraveyard
            : SelfReference.IsWholeReference(named, phrase.Card) ? new CostDef.ExileSelf(named) : null;
    }

    public string Render(CostDef.ExileSelf node, IRenderer renderer) =>
        $"Exile {node.PrintedReference}{(node.FromYourGraveyard ? Graveyard : "")}";
}
