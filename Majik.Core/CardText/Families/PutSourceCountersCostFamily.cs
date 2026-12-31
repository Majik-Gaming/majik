using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>CR 118.3, 201.5, 602.2b. A fixed marker placement before the colon, on the source itself.</summary>
public sealed class PutSourceCountersCostFamily : INodeFamily<CostDef.PutCounters>
{
    private const string Put = "Put ";
    private const string On = " on ";

    public string Id => "cost.put-source-counters";
    public NodeKind Kind => NodeKind.Cost;
    public Type NodeType => typeof(CostDef.PutCounters);
    public FamilyInfo Info { get; } = new()
    {
        Rules = ["CR 118.3", "CR 118.11", "CR 122.1", "CR 201.5", "CR 602.2b", "CR 614.16"],
        Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=352461831",
        Form = ProofForm.PerCardGames,
    };

    public CostDef.PutCounters? Read(Phrase phrase, IGrammar grammar)
    {
        var text = phrase.Text;
        if (text.StartsWith("Blight ", StringComparison.Ordinal)
            && CountQuantityFamily.Printing(text.AsSpan("Blight ".Length)) is { } blight)
            return CostDef.PutCounters.Blight(blight.Value);
        if (!text.StartsWith(Put, StringComparison.Ordinal)) return null;
        var split = text.IndexOf(On, StringComparison.Ordinal);
        if (split <= Put.Length
            || PutCountersEffectFamily.ReadCounter(text[Put.Length..split], onSource: true) is not { } cost
            || CounterWords.Of(cost.Counter) is not { Kind: CounterWordKind.Marker }) return null;
        var source = text[(split + On.Length)..];
        return SelfReference.IsWholeReference(source, phrase.Card)
            ? new(cost.Counter, cost.Count, CounterRecipient.Source, source) : null;
    }

    internal static string? Counters(CostDef.PutCounters cost) =>
        cost.Recipient == CounterRecipient.Source && CounterWords.Of(cost.Counter) is { Kind: CounterWordKind.Marker }
            ? PutCountersEffectFamily.PrintCounter(cost.Counter, cost.Count, onSource: true) : null;

    public string Render(CostDef.PutCounters node, IRenderer renderer) =>
        node.Blights ? SliceInfo.Sentence(node.RequiredCastWords()!)
        : Counters(node) is { } counters ? $"{Put}{counters}{On}{node.PrintedReference}"
            : throw new InvalidOperationException($"{Id} does not write {node}.");
}
