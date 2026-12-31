using Majik.Core.CardText.Families.SpellInstructionRows;
using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>Joins two conditions, including two singular subjects sharing a printed predicate.</summary>
public sealed class JoinedConditionFamily : INodeFamily<ConditionDef.Joined>
{
    private const string GainedAndLostLife = "You gained and lost life this turn";
    private const string GainedOrLostLife = "You gained or lost life this turn";
    private static readonly ConditionDef.Joined BothLifeChanges = new(
        new ConditionDef.CountAtLeast(new QuantityDef.LifeGainedThisTurn(), 1),
        new ConditionDef.CountAtLeast(new QuantityDef.TurnCount(QuantityDef.TurnFact.YourLifeLost), 1), Either: false);

    private const string HandPrefix = "You have exactly ";
    private const string HandSuffix = " cards in hand";

    private const string PluralVerb = " are ";
    private const string SingularVerb = " is ";

    public string Id => "condition.joined";
    public NodeKind Kind => NodeKind.Condition;
    public Type NodeType => typeof(ConditionDef.Joined);
    public FamilyInfo Info { get; } = new()
    {
        Rules = ["CR 109.5", "CR 603.4", "CR 608.2c"],
        Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=360480487",
        Form = ProofForm.PerCardGames,
    };

    public ConditionDef.Joined? Read(Phrase phrase, IGrammar grammar)
    {
        var text = phrase.Text;
        if (text == GainedAndLostLife) return BothLifeChanges;
        if (text == GainedOrLostLife) return BothLifeChanges with { Either = true };
        if (text.StartsWith(HandPrefix, StringComparison.Ordinal) && text.EndsWith(HandSuffix, StringComparison.Ordinal)
            && text[HandPrefix.Length..^HandSuffix.Length].Split(" or ") is ["zero", var count]
            && CardCount.Read(count + " cards", extended: true) is { } n)
            return new(new ConditionDef.PlayerCount(ConditionDef.CountSubject.You, ConditionDef.CountMeasure.Hand,
                    ConditionDef.CountComparison.None, 0),
                new ConditionDef.PlayerCount(ConditionDef.CountSubject.You, ConditionDef.CountMeasure.Hand,
                    ConditionDef.CountComparison.Exactly, n), Either: true, SharedPredicate: true);
        foreach (var conjunction in (ReadOnlySpan<string>)[" or ", " and "])
        {
            for (var at = text.IndexOf(conjunction, StringComparison.Ordinal); at > 0;
                at = text.IndexOf(conjunction, at + conjunction.Length, StringComparison.Ordinal))
            {
                var left = text[..at];
                var right = text[(at + conjunction.Length)..];
                if (right.Length > 0 && Read(left) is { } a && Read(Capitalise(right)) is { } b)
                    return new(a, b, conjunction == " or ");
                if (right.IndexOf(PluralVerb, StringComparison.Ordinal) is not (> 0 and var verb)) continue;
                var tail = SingularVerb + right[(verb + PluralVerb.Length)..];
                if (Read(left + tail) is { } first && Read(Capitalise(right[..verb]) + tail) is { } second)
                    return new(first, second, conjunction == " or ", SharedPredicate: true);
            }
        }
        return null;

        ConditionDef? Read(string words) => grammar.Read<ConditionDef>(NodeKind.Condition, phrase with { Text = words });
    }

    public string Render(ConditionDef.Joined node, IRenderer renderer)
    {
        if (node == BothLifeChanges) return GainedAndLostLife;
        if (node == BothLifeChanges with { Either = true }) return GainedOrLostLife;
        if (node is { Either: true, SharedPredicate: true,
            Left: ConditionDef.PlayerCount { Who: ConditionDef.CountSubject.You, Measure: ConditionDef.CountMeasure.Hand,
                Comparison: ConditionDef.CountComparison.None, Count: 0 },
            Right: ConditionDef.PlayerCount { Who: ConditionDef.CountSubject.You, Measure: ConditionDef.CountMeasure.Hand,
                Comparison: ConditionDef.CountComparison.Exactly, Count: var count } }
            && CardCount.Words(count, extended: true) is { } number)
            return HandPrefix + "zero or " + number[..^" cards".Length] + HandSuffix;
        var left = renderer.Render(NodeKind.Condition, node.Left);
        var right = renderer.Render(NodeKind.Condition, node.Right);
        var conjunction = node.Either ? " or " : " and ";
        if (node.SharedPredicate)
        {
            left = left[..left.IndexOf(SingularVerb, StringComparison.Ordinal)];
            var at = right.IndexOf(SingularVerb, StringComparison.Ordinal);
            right = right[..at] + PluralVerb + right[(at + SingularVerb.Length)..];
        }
        return left + conjunction + char.ToLowerInvariant(right[0]) + right[1..];
    }

    private static string Capitalise(string words) => char.ToUpperInvariant(words[0]) + words[1..];
}
