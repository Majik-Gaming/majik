using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>A fixed counter-removal cost with an explicit reference to the ability's source (CR 118.3, 122.5, 201.5).</summary>
public sealed class RemoveSourceCountersCostFamily : INodeFamily<CostDef.RemoveCounters>
{
    private const string Remove = "Remove ";
    private const string From = " from ";

    public string Id => "cost.remove-source-counters";
    public NodeKind Kind => NodeKind.Cost;
    public Type NodeType => typeof(CostDef.RemoveCounters);
    public FamilyInfo Info { get; } = new()
    {
        Rules = ["CR 118.3", "CR 122.5", "CR 201.5"],
        Item = "Majik-Gaming/majik#6339",
        Form = ProofForm.PerCardGames,
    };

    public CostDef.RemoveCounters? Read(Phrase phrase, IGrammar grammar)
    {
        var text = phrase.Text;
        if (!text.StartsWith(Remove, StringComparison.Ordinal)) return null;
        var split = text.IndexOf(From, StringComparison.Ordinal);
        if (split <= Remove.Length
            || PutCountersEffectFamily.ReadCounter(text[Remove.Length..split], onSource: true) is not { } cost) return null;
        var source = text[(split + From.Length)..];
        return SelfReference.IsWholeReference(source, phrase.Card) ? new(cost.Counter, cost.Count, source) : null;
    }

    public string Render(CostDef.RemoveCounters node, IRenderer renderer) =>
        PutCountersEffectFamily.PrintCounter(node.Counter, node.Count, onSource: true) is { } counters
            ? $"{Remove}{counters}{From}{node.PrintedReference}"
            : throw new InvalidOperationException($"{Id} does not write {node}.");
}
