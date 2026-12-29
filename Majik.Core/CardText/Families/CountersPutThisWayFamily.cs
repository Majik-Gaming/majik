using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>CR 122.6, 608.2c, 614.6. Count the preceding instruction's actual placements after replacements.</summary>
public sealed class CountersPutThisWayFamily : INodeFamily<ConditionDef.CountersPutThisWay>
{
    private const string Head = "You put ";
    private const string Middle = " or more ";
    private const string Tail = " counters on creatures this way";

    public string Id => "condition.counters-put-this-way";
    public NodeKind Kind => NodeKind.Condition;
    public Type NodeType => typeof(ConditionDef.CountersPutThisWay);
    public FamilyInfo Info { get; } = new()
    {
        Rules = ["CR 122.6", "CR 608.2c", "CR 614.6", "CR 616.1"],
        Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=350972447",
        Form = ProofForm.PerCardGames,
    };

    public ConditionDef.CountersPutThisWay? Read(Phrase phrase, IGrammar grammar)
    {
        var words = phrase.Text;
        if (!phrase.AsStep || !words.StartsWith(Head, StringComparison.Ordinal) || !words.EndsWith(Tail, StringComparison.Ordinal))
            return null;
        var middle = words.IndexOf(Middle, Head.Length, StringComparison.Ordinal);
        var end = words.Length - Tail.Length;
        if (middle < 0 || middle + Middle.Length >= end) return null;
        var minimum = LineText.NumberOf(words[Head.Length..middle]);
        if (minimum < 1 || PutCountersEffectFamily.CounterOf(words[(middle + Middle.Length)..end]) is not { } kind)
            return null;
        return new ConditionDef.CountersPutThisWay(kind, minimum);
    }

    public string Render(ConditionDef.CountersPutThisWay node, IRenderer renderer) =>
        LineText.NumberWord(node.Minimum) is { } number && PutCountersEffectFamily.NameOf(node.Kind) is { } words
            ? Head + number + Middle + words + Tail : throw new InvalidOperationException("No printed counter threshold.");
}
