using System.Globalization;
using System.Text.RegularExpressions;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>CR 603.4, 603.10a. Characteristics of the permanent named by a departure.</summary>
public sealed partial class DepartingPermanentConditionFamily : INodeFamily<ConditionDef.DepartingPermanent>
{
    [GeneratedRegex(@"^It had (?:(?<one>a) (?<single>\S+) counter|(?<no>no )?(?<kind>\S+ )?counters|(?<number>[a-z]+) or more (?<plural>\S+) counters) on it$")]
    private static partial Regex Counters();

    public string Id => "condition.departing-permanent";
    public NodeKind Kind => NodeKind.Condition;
    public Type NodeType => typeof(ConditionDef.DepartingPermanent);
    public FamilyInfo Info { get; } = new()
    {
        Rules = ["CR 122.1", "CR 208.1", "CR 603.4", "CR 603.10a"],
        Item = ConditionPhrases.Item,
        Form = ProofForm.PerCardGames,
    };

    public ConditionDef.DepartingPermanent? Read(Phrase phrase, IGrammar grammar)
    {
        if (phrase.Text is "It isn't a token" or "It's not a token")
            return new(!ObjectFilter.Token, ContractedSubject: phrase.Text == "It's not a token");

        if (phrase.Text.Contains(" power was ", StringComparison.Ordinal)
            && PowerIsFamily.ReadBound(phrase.Text, past: true) is { } power)
            return new(power.AsFilter(), power.Whose);

        if (!phrase.Text.StartsWith("It had ", StringComparison.Ordinal)
            || !phrase.Text.EndsWith(" counters on it", StringComparison.Ordinal)
                && !phrase.Text.EndsWith(" counter on it", StringComparison.Ordinal)) return null;

        var match = Counters().Match(phrase.Text);
        if (!match.Success) return null;
        var kind = match.Groups["single"].Success ? match.Groups["single"].Value
            : match.Groups["plural"].Success ? match.Groups["plural"].Value : match.Groups["kind"].Value.TrimEnd();
        if (kind.Length != 0 && CounterWords.Of(kind) is null) return null;
        var count = match.Groups["number"].Success
            ? Array.IndexOf(KeywordActionLineFamily.Words, match.Groups["number"].Value) : 1;
        if (count < 1) return null;
        var filter = ObjectFilter.HasCounters(kind.Length == 0 ? null : CounterWords.Of(kind)!.Counter, count);
        return new(match.Groups["no"].Success ? !filter : filter);
    }

    public string Render(ConditionDef.DepartingPermanent node, IRenderer renderer) => node.Test switch
    {
        ObjectFilter.Not { A: ObjectFilter.IsAToken } => node.ContractedSubject ? "It's not a token" : "It isn't a token",
        ObjectFilter.WithCounters { Kind: null, AtLeast: 1 } => "It had counters on it",
        ObjectFilter.WithCounters { Kind: { } kind, AtLeast: 1 } =>
            $"It had a {CounterWords.Of(kind)!.Word} counter on it",
        ObjectFilter.WithCounters { Kind: { } kind, AtLeast: var count } =>
            $"It had {KeywordActionLineFamily.Words[count]} or more {CounterWords.Of(kind)!.Word} counters on it",
        ObjectFilter.Not { A: ObjectFilter.WithCounters { Kind: { } kind, AtLeast: 1 } } =>
            $"It had no {CounterWords.Of(kind)!.Word} counters on it",
        ObjectFilter.Not { A: ObjectFilter.WithCounters { Kind: null, AtLeast: 1 } } => "It had no counters on it",
        ObjectFilter.PowerCompared power => $"{node.Pronoun} power was {power.Value.ToString(CultureInfo.InvariantCulture)} "
            + $"or {(power.AtLeast ? "greater" : "less")}",
        _ => throw new InvalidOperationException($"Unsupported departure predicate {node.Test}."),
    };
}
