using System.Globalization;
using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>"Pay N life" as an activated cost (CR 119.4, 602.2b).</summary>
public sealed class LifeCostFamily : INodeFamily<CostDef.Life>
{
    public string Id => "cost.life";
    public NodeKind Kind => NodeKind.Cost;
    public Type NodeType => typeof(CostDef.Life);
    public FamilyInfo Info { get; } = new()
    {
        Rules = ["CR 119.4", "CR 602.2b"],
        Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=348796623",
        Form = ProofForm.PerCardGames,
    };

    public CostDef.Life? Read(Phrase phrase, IGrammar grammar) => ReadPrice(phrase.Text, "Pay ");

    internal static CostDef.Life? ReadPrice(string words, string prefix) =>
        words.Length > prefix.Length + 5 && words.StartsWith(prefix, StringComparison.Ordinal)
        && words.EndsWith(" life", StringComparison.Ordinal)
        && words[prefix.Length] is >= '1' and <= '9'
        && int.TryParse(words.AsSpan(prefix.Length, words.Length - prefix.Length - 5),
            NumberStyles.None, CultureInfo.InvariantCulture, out var amount)
            ? new CostDef.Life(amount) : null;

    public string Render(CostDef.Life node, IRenderer renderer) => $"Pay {DefinitionLiterals.Number(node.Amount)} life";
}
