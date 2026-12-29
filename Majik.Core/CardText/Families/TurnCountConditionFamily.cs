using System.Globalization;
using System.Text.RegularExpressions;
using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>Player-scoped thresholds on the turn's facts (CR 109.5, 119.3, 508.1, 601.2i, 700.4).</summary>
public sealed partial class TurnCountConditionFamily : INodeFamily<ConditionDef.CountAtLeast>
{
    private static readonly (string Words, QuantityDef.TurnFact Fact)[] Events =
    [
        ("A creature died this turn", QuantityDef.TurnFact.CreatureDeaths),
        ("An opponent lost life this turn", QuantityDef.TurnFact.OpponentLifeLost),
        ("You attacked this turn", QuantityDef.TurnFact.YourAttackers),
        ("You've cast another spell this turn", QuantityDef.TurnFact.SpellsCast),
        ("You've cast a noncreature spell this turn", QuantityDef.TurnFact.NoncreatureSpellsCast),
        ("You've cast an instant or sorcery spell this turn", QuantityDef.TurnFact.InstantOrSorcerySpellsCast),
    ];

    [GeneratedRegex(@"\AYou've gained (?<minimum>[1-9][0-9]*) or more life this turn\z")]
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
        if (!text.EndsWith(" this turn", StringComparison.Ordinal)) return null;
        foreach (var (words, fact) in Events)
            if (text == words) return new(new QuantityDef.TurnCount(fact), 1);
        if (text == "You gained life this turn") return new(new QuantityDef.LifeGainedThisTurn(), 1);
        return LifeThreshold().Match(text) is { Success: true } match
            && int.TryParse(match.Groups["minimum"].ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture, out var minimum)
            && minimum > 1 ? new(new QuantityDef.LifeGainedThisTurn(), minimum) : null;
    }

    public string Render(ConditionDef.CountAtLeast node, IRenderer renderer)
    {
        if (node.Count is QuantityDef.LifeGainedThisTurn)
            return node.Minimum == 1 ? "You gained life this turn"
                : $"You've gained {DefinitionLiterals.Number(node.Minimum)} or more life this turn";
        foreach (var (words, fact) in Events)
            if (node is { Count: QuantityDef.TurnCount turn, Minimum: 1 } && turn == new QuantityDef.TurnCount(fact))
                return words;
        throw new ArgumentException($"This condition has no printed turn wording: {node}.", nameof(node));
    }
}
