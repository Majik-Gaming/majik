using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>One announced slot that can return a spell to its owner's hand (CR 400.3, 608.2b).</summary>
internal static class ReturnSpellToHandPhrase
{
    private const string Verb = "return ";
    internal const string Destination = " to its owner's hand";

    internal static EffectDef.ReturnSpellToOwnersHand? Read(string words, IGrammar grammar)
    {
        if (words.Length <= Verb.Length + Destination.Length
            || !words.StartsWith(Verb, StringComparison.Ordinal) || !words.EndsWith(Destination, StringComparison.Ordinal))
            return null;
        return ReadTarget(words[Verb.Length..^Destination.Length]) is { } target
            ? new EffectDef.ReturnSpellToOwnersHand(grammar.DeclareTarget(target)) : null;
    }

    private static TargetSpec? ReadTarget(string phrase) =>
        phrase.StartsWith("target spell or ", StringComparison.Ordinal)
            ? SpellOrPermanentTargetPhrase.Read(phrase) : StackTargetPhrase.ReadSpell(phrase);

    internal static string? Write(TargetSpec target) =>
        (StackTargetPhrase.Print(target) ?? SpellOrPermanentTargetPhrase.Print(target)) is { } words
        && ReadTarget(words) == target ? Verb + words + Destination : null;
}
