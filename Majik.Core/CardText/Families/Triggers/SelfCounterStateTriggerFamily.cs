using System.Text.RegularExpressions;
using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>"When there are N or more [word] counters on [source]" and "When [source] has N or more [word] counters on it"
/// (CR 603.8, 122.1). The counter words are those of the one table.</summary>
public sealed partial class SelfCounterStateTriggerFamily : INodeFamily<TriggerDef.SelfCounterState>
{
    [GeneratedRegex(@"^When (?:there are (?<count>[a-z]+) or more (?<kind>[^ ]+(?: strike)?) counters on (?<self>.+)"
        + @"|(?<has>.+?) has (?<hascount>[a-z]+) or more (?<haskind>[^ ]+(?: strike)?) counters on it)$")]
    private static partial Regex Printed();

    public string Id => "trigger.self-counter-state";
    public NodeKind Kind => NodeKind.Trigger;
    public Type NodeType => typeof(TriggerDef.SelfCounterState);
    public FamilyInfo Info { get; } = TriggerPhrases.Info("CR 122.1", "CR 603.8");

    public TriggerDef.SelfCounterState? Read(Phrase phrase, IGrammar grammar)
    {
        if (Printed().Match(phrase.Text) is not { Success: true } m) return null;
        var has = m.Groups["has"].Success;
        var self = m.Groups[has ? "has" : "self"].Value;
        var count = Array.IndexOf(KeywordActionLineFamily.Words, m.Groups[has ? "hascount" : "count"].Value);
        if (count < 2 || self == WholeLineFamily.OwnName || !SelfReference.IsWholeReference(self, phrase.Card)
            || CounterWords.Of(m.Groups[has ? "haskind" : "kind"].Value) is not { } word) return null;
        return new TriggerDef.SelfCounterState(word.Counter, count, self) { SaysHas = has };
    }

    public string Render(TriggerDef.SelfCounterState node, IRenderer renderer)
    {
        var counters = $"{KeywordActionLineFamily.Words[node.AtLeast]} or more {CounterWords.Of(node.Counter)!.Word} counters on";
        return node.SaysHas
            ? $"When {node.PrintedReference} has {counters} it"
            : $"When there are {counters} {node.PrintedReference}";
    }
}
