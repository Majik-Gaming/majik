using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>
/// "[This artifact] becomes a copy of [another] target [permanent] until end of turn(, except ...)", without the final period:
/// the reader and writer of <see cref="EffectDef.BecomeCopy"/> in an activation (CR 115.1, 707.2, 707.9, 514.2). The subject is
/// the source, by "this [type]" or by the card's own name. The target is one permanent on the battlefield, in the forms of
/// <see cref="TargetPhraseFamily"/>, and the exceptions are those of <see cref="CopyExceptionPhrase"/>. A copy with no end, a
/// card in another zone, "except it has this ability" and every other wording are no instruction of it.
/// </summary>
internal static class BecomeCopyPhrase
{
    internal const string Verb = " becomes a copy of ";
    private const string Until = " until end of turn";
    private const string Except = ", except ";

    private static readonly string[] This =
        ["this artifact", "this creature", "this enchantment", "this land", "this permanent", "this Vehicle"];


    internal static EffectDef? Read(Phrase phrase, IGrammar grammar)
    {
        var words = phrase.Text;
        var verb = words.IndexOf(Verb, StringComparison.Ordinal);
        if (verb <= 0) return null;
        var subject = words[..verb];
        if (subject.StartsWith("This ", StringComparison.Ordinal)) subject = SliceInfo.Lower(subject);
        if (!This.Contains(subject) && !(phrase.Card is { } card && SelfReference.IsWholeReference(subject, card))) return null;

        var rest = words[(verb + Verb.Length)..];
        var until = rest.IndexOf(Until, StringComparison.Ordinal);
        if (until < 0) return null;
        var after = rest[(until + Until.Length)..];
        rest = rest[..until];
        CopyExceptionsDef? except = null;
        CopyExceptionWording? wording = null;
        if (after.Length > 0)
        {
            if (!after.StartsWith(Except, StringComparison.Ordinal)
                || ReadExceptions(after[Except.Length..], phrase.Card?.Name ?? "") is not var (read, printed)) return null;
            (except, wording) = (read, printed);
        }

        if (!rest.StartsWith("target ", StringComparison.Ordinal) && !rest.StartsWith("another target ", StringComparison.Ordinal))
            return null;
        if (new TargetPhraseFamily().Read(new Phrase(rest), Grammar.Engine.Start()) is not { } target
            || !TokenCopyPhrase.OnePermanent(target)) return null;
        return new EffectDef.BecomeCopy(new CopiedObject.Target(grammar.DeclareTarget(target)), subject, except, wording);
    }

    private static (CopyExceptionsDef, CopyExceptionWording?)? ReadExceptions(string words, string ownName)
    {
        foreach (var his in (ReadOnlySpan<bool>)[false, true])
        foreach (var first in (ReadOnlySpan<bool>)[false, true])
        {
            var wording = first || his ? new CopyExceptionWording(first, his) : null;
            if (CopyExceptionPhrase.Read(words, ownName, wording) is { } read) return (read, wording);
        }

        return null;
    }

    /// <summary>The words of <paramref name="effect"/>, or null when it has none here.</summary>
    internal static string? Write(EffectDef effect, Func<int, TargetSpec> target)
    {
        if (effect is not EffectDef.BecomeCopy { Of: CopiedObject.Target chosen } copy
            || !TokenCopyPhrase.OnePermanent(target(chosen.Slot))) return null;
        var words = copy.PrintedReference + Verb + TargetPhraseFamily.Print(target(chosen.Slot)) + Until;
        if (copy.Except is not { } except) return words;
        // CR 201.5: a name the exceptions state is the card's own, which the subject spells.
        return CopyExceptionPhrase.Write(except, except.Name ?? "", copy.Wording) is { } stated
            ? words + Except + stated : null;
    }
}
