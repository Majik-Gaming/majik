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
    /// <param name="onAttack">The words are an attack trigger's: a condition that asks the attack is read there only.</param>
    internal static ConditionDef? Condition(string words, CardEntity? card, bool onAttack = false)
    {
        if (words.Length == 0 || !char.IsLower(words[0])) return null;
        var sentence = char.ToUpperInvariant(words[0]) + words[1..];
        var session = Grammar.Engine.Start(card);
        return session.Read<ConditionDef>(NodeKind.Condition, new Phrase(sentence, card)) is { } condition
            && (onAttack || !condition.AsksTheAttack)
            && session.Render(NodeKind.Condition, condition) == sentence
            ? condition
            : null;
    }
}
