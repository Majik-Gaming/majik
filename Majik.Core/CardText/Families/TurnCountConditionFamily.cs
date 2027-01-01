using System.Globalization;
using System.Text.RegularExpressions;
using Majik.Core.CardText.Families.SpellInstructionRows;
using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>Player-scoped thresholds on the board and the turn's facts (CR 109.5, 119.3, 201.2, 508.1, 601.2i, 700.4).</summary>
public sealed partial class TurnCountConditionFamily : INodeFamily<ConditionDef.CountAtLeast>
{
    private const string Control = "You control ";
    private const string NoCasts = "You haven't cast a spell this turn";
    private const string More = " or more ";
    private static readonly (string Verb, string Noun, QuantityDef.TurnFact Fact)[] Thresholds =
    [
        ("You've drawn ", "cards", QuantityDef.TurnFact.CardsDrawn),
        ("You've cast ", "spells", QuantityDef.TurnFact.SpellsCast),
        ("You've cast ", "noncreature spells", QuantityDef.TurnFact.NoncreatureSpellsCast),
    ];

    private static readonly (string Words, QuantityDef.TurnFact Fact)[] Events =
    [
        ("A creature died this turn", QuantityDef.TurnFact.CreatureDeaths),
        ("A creature died under your control this turn", QuantityDef.TurnFact.YourCreatureDeaths),
        ("An opponent lost life this turn", QuantityDef.TurnFact.OpponentLifeLost),
        ("You lost life this turn", QuantityDef.TurnFact.YourLifeLost),
        ("You attacked this turn", QuantityDef.TurnFact.YourAttackers),
        ("You've cast another spell this turn", QuantityDef.TurnFact.SpellsCast),
        ("You've cast a noncreature spell this turn", QuantityDef.TurnFact.NoncreatureSpellsCast),
        ("You've cast a creature spell this turn", QuantityDef.TurnFact.CreatureSpellsCast),
        ("You've cast a historic spell this turn", QuantityDef.TurnFact.HistoricSpellsCast),
        ("You've cast an instant or sorcery spell this turn", QuantityDef.TurnFact.InstantOrSorcerySpellsCast),
        (Departed, QuantityDef.TurnFact.Departures),
    ];

    private const string Departed = "A permanent left the battlefield under your control this turn";
    private const string DepartedOtherWords = "A permanent you controlled left the battlefield this turn";

    [GeneratedRegex(@"\AYou(?<contracted>'ve)? gained (?<minimum>[1-9][0-9]*) or more life this turn\z")]
    private static partial Regex LifeThreshold();

    public string Id => "condition.turn-count";
    public NodeKind Kind => NodeKind.Condition;
    public Type NodeType => typeof(ConditionDef.CountAtLeast);
    public FamilyInfo Info { get; } = new()
    {
        Rules = ["CR 119.3", "CR 508.1", "CR 601.2i", "CR 700.4"],
        Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=360729096",
        Form = ProofForm.PerCardGames,
    };

    public ConditionDef.CountAtLeast? Read(Phrase phrase, IGrammar grammar)
    {
        var text = phrase.Text;
        if (text.StartsWith(Control, StringComparison.Ordinal) && text.EndsWith(" with different names", StringComparison.Ordinal))
        {
            var at = text.IndexOf(More, StringComparison.Ordinal);
            if (at > Control.Length && Array.IndexOf(KeywordActionLineFamily.Words, text[Control.Length..at]) is >= 2 and var count
                && CountNoun.ReadControlledNames(text[(at + More.Length)..]) is { } names)
                return new(new QuantityDef.InView(names), count);
        }
        if (!text.EndsWith(" this turn", StringComparison.Ordinal)) return null;
        if (text == NoCasts) return new(new QuantityDef.TurnCount(QuantityDef.TurnFact.SpellsCast), 1) { Negated = true };
        foreach (var (words, fact) in Events)
            if (text == words) return new(new QuantityDef.TurnCount(fact), 1);
        if (text == DepartedOtherWords)
            return new(new QuantityDef.TurnCount(QuantityDef.TurnFact.Departures), 1) { OtherWording = true };
        if (text == "You gained life this turn") return new(new QuantityDef.LifeGainedThisTurn(), 1);
        foreach (var (verb, noun, fact) in Thresholds)
        {
            var ending = $"{More}{noun} this turn";
            if (text.Length > verb.Length + ending.Length && text.StartsWith(verb, StringComparison.Ordinal)
                && text.EndsWith(ending, StringComparison.Ordinal)
                && CardCount.Read(text[verb.Length..^ending.Length] + " cards", extended: true) is { } count)
                return new(new QuantityDef.TurnCount(fact), count);
        }
        return LifeThreshold().Match(text) is { Success: true } match
            && int.TryParse(match.Groups["minimum"].ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture, out var minimum)
            && minimum > 1
            ? new(new QuantityDef.LifeGainedThisTurn(), minimum) { OtherWording = !match.Groups["contracted"].Success }
            : null;
    }

    public string Render(ConditionDef.CountAtLeast node, IRenderer renderer)
    {
        if (node is { Negated: false, Count: QuantityDef.InView names, Minimum: >= 2 }
            && node.Minimum < KeywordActionLineFamily.Words.Length && CountNoun.PrintControlledNames(names.Expression) is { } controlled)
            return Control + KeywordActionLineFamily.Words[node.Minimum] + More + controlled;
        if (node is { Negated: false, Count: QuantityDef.LifeGainedThisTurn })
            return node.Minimum == 1 ? "You gained life this turn"
                : $"You{(node.OtherWording ? "" : "'ve")} gained {DefinitionLiterals.Number(node.Minimum)} or more life this turn";
        if (node is { Negated: false, Minimum: 1, OtherWording: true,
                Count: QuantityDef.TurnCount { Fact: QuantityDef.TurnFact.Departures } })
            return DepartedOtherWords;
        foreach (var (words, fact) in Events)
            if (node is { Count: QuantityDef.TurnCount turn, Minimum: 1 } && turn == new QuantityDef.TurnCount(fact))
            {
                if (!node.Negated) return words;
                if (fact == QuantityDef.TurnFact.SpellsCast) return NoCasts;
            }
        foreach (var (verb, noun, fact) in Thresholds)
            if (node is { Negated: false, Minimum: > 1, Count: QuantityDef.TurnCount turn } && turn == new QuantityDef.TurnCount(fact)
                && CardCount.Words(node.Minimum, extended: true) is { } words)
                return $"{verb}{words[..^6]}{More}{noun} this turn";
        throw new ArgumentException($"This condition has no printed turn wording: {node}.", nameof(node));
    }
}
