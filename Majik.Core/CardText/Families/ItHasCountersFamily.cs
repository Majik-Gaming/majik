using System.Text.RegularExpressions;
using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>A lower or upper bound on the source's counters of one kind (CR 122.1, 603.4).</summary>
public sealed partial class ItHasCountersFamily : INodeFamily<ConditionDef.SelfCounterThreshold>
{
    [GeneratedRegex(@"^It has (?<count>[a-z]+) or more (?<kind>\S+) counters on it$")]
    private static partial Regex AtLeast();

    [GeneratedRegex(@"^(?<subject>It|This [a-z]+) has fewer than (?<count>[a-z]+) (?<kind>\S+) counters on it$")]
    private static partial Regex FewerThan();

    [GeneratedRegex(@"^(?<subject>It|This [a-z]+) (?:(?<no>has no) (?<plural>\S+) counters|doesn't have a (?<singular>\S+) counter) on it$")]
    private static partial Regex NoCounters();

    public string Id => "condition.it-has-counters";

    public NodeKind Kind => NodeKind.Condition;

    public Type NodeType => typeof(ConditionDef.SelfCounterThreshold);

    public FamilyInfo Info { get; } = new()
    {
        Rules = ["CR 122.1", "CR 603.4"],
        Item = ConditionPhrases.Item,
        Form = ProofForm.PerCardGames,
    };

    public ConditionDef.SelfCounterThreshold? Read(Phrase phrase, IGrammar grammar)
    {
        if (NoCounters().Match(phrase.Text) is { Success: true } zero)
        {
            var zeroSubject = SliceInfo.Lower(zero.Groups["subject"].Value);
            var plural = zero.Groups["no"].Success;
            var word = zero.Groups[plural ? "plural" : "singular"].Value;
            return (zeroSubject == "it" || SelfReference.IsWholeReference(zeroSubject, phrase.Card))
                && CounterWords.Of(word) is { Kind: CounterWordKind.Marker or CounterWordKind.Size } zeroKind
                ? new ConditionDef.SelfHasFewerCounters(zeroKind.Counter, 1, zeroSubject) { SpellsHasNo = plural } : null;
        }
        var below = phrase.Text.Contains(" has fewer than ", StringComparison.Ordinal);
        var match = (below ? FewerThan() : AtLeast()).Match(phrase.Text);
        if (!match.Success) return null;
        var count = Array.IndexOf(KeywordActionLineFamily.Words, match.Groups["count"].Value);
        if (count < 2 || CounterWords.Of(match.Groups["kind"].Value) is not { } kind) return null;
        if (!below)
            return kind.Kind == CounterWordKind.Size || (phrase.AsStep && kind.Kind == CounterWordKind.Marker)
                ? new ConditionDef.SelfHasCounters(kind.Counter, count) : null;
        var subject = SliceInfo.Lower(match.Groups["subject"].Value);
        return kind.Kind is CounterWordKind.Marker or CounterWordKind.Size
            && (subject == "it" || SelfReference.IsWholeReference(subject, phrase.Card))
            ? new ConditionDef.SelfHasFewerCounters(kind.Counter, count, subject)
            : null;
    }

    public string Render(ConditionDef.SelfCounterThreshold node, IRenderer renderer) => node switch
    {
        ConditionDef.SelfHasCounters atLeast =>
            $"It has {KeywordActionLineFamily.Words[atLeast.AtLeast]} or more {CounterWords.Of(atLeast.Kind)!.Word} counters on it",
        ConditionDef.SelfHasFewerCounters { Below: 1 } zero =>
            $"{SliceInfo.Sentence(zero.PrintedReference)} {(zero.SpellsHasNo ? "has no" : "doesn't have a")} "
            + $"{CounterWords.Of(zero.Kind)!.Word} {(zero.SpellsHasNo ? "counters" : "counter")} on it",
        ConditionDef.SelfHasFewerCounters fewer =>
            $"{SliceInfo.Sentence(fewer.PrintedReference)} has fewer than {KeywordActionLineFamily.Words[fewer.Below]} "
            + $"{CounterWords.Of(fewer.Kind)!.Word} counters on it",
        _ => throw new InvalidOperationException($"Unknown counter threshold {node}."),
    };
}
