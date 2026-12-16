using System.Text.RegularExpressions;
using Majik.Core.Definitions;
using Majik.Core.Counters;

namespace Majik.Core.CardText.Families;

/// <summary>
/// "It has five or more +1/+1 counters on it": the judged permanent has at least that many counters of the kind.
/// </summary>
public sealed partial class ItHasCountersFamily : INodeFamily<ConditionDef.SelfHasCounters>
{
    [GeneratedRegex(@"^It has (?<count>[a-z]+) or more (?<kind>\+1/\+1|-1/-1) counters on it$")]
    private static partial Regex Printed();

    public string Id => "condition.it-has-counters";

    public NodeKind Kind => NodeKind.Condition;

    public Type NodeType => typeof(ConditionDef.SelfHasCounters);

    public FamilyInfo Info { get; } = new()
    {
        Rules = ["CR 122.1"],
        Item = ConditionPhrases.Item,
        Form = ProofForm.PerCardGames,
    };

    public ConditionDef.SelfHasCounters? Read(Phrase phrase, IGrammar grammar)
    {
        if (Printed().Match(phrase.Text) is not { Success: true } m) return null;
        var count = Array.IndexOf(KeywordActionLineFamily.Words, m.Groups["count"].Value);
        if (count < 2) return null;
        var kind = m.Groups["kind"].Value == "+1/+1" ? CounterType.PlusOnePlusOne : CounterType.MinusOneMinusOne;
        return new ConditionDef.SelfHasCounters(kind, count);
    }

    public string Render(ConditionDef.SelfHasCounters node, IRenderer renderer) =>
        $"It has {KeywordActionLineFamily.Words[node.AtLeast]} or more {node.Kind.Name} counters on it";
}
