using Majik.Core.CardData;
using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>What the condition families about a permanent share.</summary>
internal static class ConditionPhrases
{
    public const string Item = "Majik-Gaming/majik#6269";

    /// <summary>The conditions the attack restrictions added.</summary>
    public const string AttackItem = "Majik-Gaming/majik#6279";

    /// <summary>The condition printed after "unless", "if" or "as long as", or null when no family reads it and renders it
    /// back to the same words.</summary>
    /// <param name="onAttack">A condition about an attack is allowed.</param>
    /// <param name="withEventObject">A condition about a trigger's event object is allowed.</param>
    /// <param name="intervening">Conditions tied to the trigger's firing are allowed.</param>
    /// <param name="asStep">A condition on an instruction reached during resolution.</param>
    internal static ConditionDef? Condition(string words, CardEntity? card, bool onAttack = false,
        bool withEventObject = false, bool intervening = false, bool asStep = false)
    {
        if (words.Length == 0 || !char.IsLower(words[0]) && !words.Contains(" entered ", StringComparison.Ordinal)) return null;
        var sentence = char.ToUpperInvariant(words[0]) + words[1..];
        var session = Grammar.Engine.Start(card);
        return session.Read<ConditionDef>(NodeKind.Condition, new Phrase(sentence, card) { AsStep = asStep }) is { } condition
            && (intervening || !NeedsIntervening(condition))
            && (onAttack || !condition.AsksTheAttack)
            && (withEventObject || !condition.AsksTheEventObject)
            && session.Render(NodeKind.Condition, condition) == sentence
            ? condition
            : null;
    }

    private static bool NeedsIntervening(ConditionDef condition) => condition switch
    {
        ConditionDef.SourceWasCastByYou => true,
        ConditionDef.NoManaSpentOnTriggeringSpell => true,
        // CR 603.4. This wording has a game as an intervening condition on a trigger.
        ConditionDef.CountAtLeast { Count: QuantityDef.TurnCount { Fact: QuantityDef.TurnFact.OpponentLifeLost } } => true,
        ConditionDef.Joined joined => NeedsIntervening(joined.Left) || NeedsIntervening(joined.Right),
        _ => false,
    };
}
