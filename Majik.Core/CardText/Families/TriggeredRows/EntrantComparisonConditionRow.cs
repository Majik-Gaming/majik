using System.Text.RegularExpressions;
using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>CR 603.4, 608.2h. The comparison needs one battlefield object, never a batch of arrivals.</summary>
internal sealed class EntrantComparisonConditionRow : TriggerConditionRow
{
    internal const string Name = "entrant-comparison";
    internal override string Id => Name;
    internal override bool Matches(ConditionDef condition) => condition is ConditionDef.EntrantComparedWithSource;
    internal override TriggerOffer Needs(ConditionDef condition) => TriggerOffer.Source;
    internal override bool AcceptsEvent(TriggerDef trigger) =>
        trigger is TriggerDef.ObjectEnters { OneOrMore: false } or TriggerDef.WatchedEntersOrDies;
}

/// <summary>Printed relative power and toughness comparisons (CR 208.3, 603.4, 702.100a).</summary>
public sealed partial class EntrantComparisonConditionFamily : INodeFamily<ConditionDef.EntrantComparedWithSource>
{
    [GeneratedRegex(@"^(?<whose>It|That creature) has (?<direction>greater|less) (?<measure>power or toughness|power|toughness) than (?<source>.+)$",
        RegexOptions.CultureInvariant)]
    private static partial Regex Has();

    [GeneratedRegex(@"^That creature's (?<measure>power|toughness) is (?<direction>greater|less) than (?<source>.+)'s$",
        RegexOptions.CultureInvariant)]
    private static partial Regex Possessive();

    [GeneratedRegex(@"^Its (?<measure>power|toughness) is (?<direction>greater|less) than (?<source>.+)'s \k<measure>$",
        RegexOptions.CultureInvariant)]
    private static partial Regex Its();

    [GeneratedRegex(@"^Its power is (?<direction>greater|less) than (?<source>.+)'s power or its toughness is \k<direction> than \k<source>'s toughness$",
        RegexOptions.CultureInvariant)]
    private static partial Regex Each();

    public string Id => "condition.entrant-compared-with-source";
    public NodeKind Kind => NodeKind.Condition;
    public Type NodeType => typeof(ConditionDef.EntrantComparedWithSource);
    public FamilyInfo Info { get; } = new()
    {
        Rules = ["CR 208.3", "CR 400.7", "CR 603.4", "CR 608.2h", "CR 702.100"],
        Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=352462103",
        Form = ProofForm.PerCardGames,
    };

    public ConditionDef.EntrantComparedWithSource? Read(Phrase phrase, IGrammar grammar)
    {
        var text = phrase.Text;
        if (!text.Contains(" than ", StringComparison.Ordinal)) return null;
        if (Has().Match(text) is { Success: true } has)
            return Build(has, has.Groups["whose"].Value == "It"
                ? EntrantComparisonWords.ItHas : EntrantComparisonWords.ThatCreatureHas, phrase);
        if (Possessive().Match(text) is { Success: true } possessive)
            return Build(possessive, EntrantComparisonWords.ThatCreatures, phrase);
        if (Its().Match(text) is { Success: true } its)
            return Build(its, EntrantComparisonWords.Its, phrase);
        return Each().Match(text) is { Success: true } each
            ? Build(each, EntrantComparisonWords.EachCharacteristic, phrase) : null;
    }

    private static ConditionDef.EntrantComparedWithSource? Build(Match match, EntrantComparisonWords words, Phrase phrase)
    {
        var source = match.Groups["source"].Value;
        if (!SelfReference.IsWholeReference(source, phrase.Card)) return null;

        var measure = match.Groups["measure"].Value switch
        {
            "power" => EntrantMeasure.Power,
            "toughness" => EntrantMeasure.Toughness,
            _ => EntrantMeasure.PowerOrToughness,
        };
        return new(measure, match.Groups["direction"].Value == "greater", new Affected.ThisObject(source), words);
    }

    public string Render(ConditionDef.EntrantComparedWithSource node, IRenderer renderer)
    {
        var source = node.Source.PrintedReference ?? "this creature";
        var direction = node.Greater ? "greater" : "less";
        var measure = node.Measure switch
        {
            EntrantMeasure.Power => "power",
            EntrantMeasure.Toughness => "toughness",
            _ => "power or toughness",
        };
        return node.Words switch
        {
            EntrantComparisonWords.ItHas => $"It has {direction} {measure} than {source}",
            EntrantComparisonWords.ThatCreatureHas => $"That creature has {direction} {measure} than {source}",
            EntrantComparisonWords.ThatCreatures => $"That creature's {measure} is {direction} than {source}'s",
            EntrantComparisonWords.Its => $"Its {measure} is {direction} than {source}'s {measure}",
            EntrantComparisonWords.EachCharacteristic =>
                $"Its power is {direction} than {source}'s power or its toughness is {direction} than {source}'s toughness",
            _ => throw new InvalidOperationException($"Unrecognised wording: {node.Words}."),
        };
    }
}
