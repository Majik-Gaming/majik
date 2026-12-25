using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>
/// "create a token that's a copy of target [permanent](, except ...)", the one reader and writer every frame uses, without
/// the final period and in lower case (CR 111.1, 115.1, 707.2, 707.9). The target is one permanent on the battlefield, in the
/// forms of <see cref="TargetPhraseFamily"/>, and the exceptions are those of <see cref="CopyExceptionPhrase"/>. A card in
/// another zone, a player, several targets and every other wording are no instruction of it.
/// </summary>
internal static class TokenCopyPhrase
{
    internal const string Start = "create a token that's a copy of ";
    private const string Two = "create two tokens that are copies of ";
    private const string Except = ", except ";
    private const string It = "it";

    // "That creature" and the like, the permanent the event named (CR 608.2h). "That card" is a card in another zone.
    private static readonly string[] That =
        ["that artifact", "that creature", "that enchantment", "that land", "that permanent"];

    // The words that name a source that is no card name (CR 201.5).
    private static readonly string[] This =
        ["this artifact", "this creature", "this enchantment", "this land", "this permanent", "this Equipment", "this Vehicle"];

    /// <summary>The instruction of a triggered ability (CR 603.3d, 707.2): a copy of the source, of the permanent the event
    /// named or of a target, one or two tokens. "It" is the source when the event is the source's own, else the permanent
    /// the event named. Null for any other words.</summary>
    internal static EffectDef? ReadTriggered(Phrase phrase, IGrammar grammar)
    {
        var words = phrase.Text;
        var count = words.StartsWith(Start, StringComparison.Ordinal) ? 1
            : words.StartsWith(Two, StringComparison.Ordinal) ? 2 : 0;
        if (count == 0) return null;
        var rest = words[(count == 1 ? Start.Length : Two.Length)..];
        CopyExceptionsDef? except = null;
        var at = rest.IndexOf(Except, StringComparison.Ordinal);
        if (at >= 0)
        {
            except = CopyExceptionPhrase.Read(rest[(at + Except.Length)..], ownName: "");
            if (except is null || except.Name is not null) return null;
            rest = rest[..at];
        }

        CopiedObject copied;
        if (rest.StartsWith("target ", StringComparison.Ordinal) || rest.StartsWith("another target ", StringComparison.Ordinal))
        {
            if (new TargetPhraseFamily().Read(new Phrase(rest), Grammar.Engine.Start()) is not { } target
                || !OnePermanent(target)) return null;
            copied = new CopiedObject.Target(grammar.DeclareTarget(target));
        }
        else if (rest == It)
            copied = phrase.Referent == Referent.Source ? new CopiedObject.ThisObject(It) : new CopiedObject.TriggeringPermanent(It);
        else if (That.Contains(rest))
            copied = new CopiedObject.TriggeringPermanent(rest);
        else if (This.Contains(rest) || phrase.Card is { } card && SelfReference.IsWholeReference(rest, card))
            copied = new CopiedObject.ThisObject(rest);
        else
            return null;

        return new EffectDef.CreateTokenCopies(copied, new QuantityDef.Fixed(count), except);
    }

    /// <summary>The words of a triggered ability's copy instruction, its target read through
    /// <paramref name="target"/>, or null when it has none here.</summary>
    internal static string? WriteTriggered(EffectDef effect, Func<int, TargetSpec> target)
    {
        if (effect is not EffectDef.CreateTokenCopies { Count: QuantityDef.Fixed { Value: 1 or 2 } count } copy) return null;
        var copied = copy.Of switch
        {
            CopiedObject.Target chosen => OnePermanent(target(chosen.Slot)) ? TargetPhraseFamily.Print(target(chosen.Slot)) : null,
            CopiedObject.ThisObject self => self.PrintedReference,
            CopiedObject.TriggeringPermanent named => named.Words,
            _ => null,
        };
        if (copied is null) return null;
        var words = (count.Value == 1 ? Start : Two) + copied;
        if (copy.Except is not { } except) return words;
        if (except.Name is not null || CopyExceptionPhrase.Write(except, "") is not { } stated) return null;
        // Where "it" has just named the original, the exception is of "the token" (Miirym's words).
        if (copy.Of is CopiedObject.TriggeringPermanent { Words: It })
            stated = stated.Replace("it has ", "the token has ", StringComparison.Ordinal)
                .Replace("it isn't ", "the token isn't ", StringComparison.Ordinal);
        return words + Except + stated;
    }

    /// <summary>The instruction of <paramref name="words"/>, its target declared in <paramref name="grammar"/>, or null.</summary>
    internal static EffectDef? Read(string words, IGrammar grammar)
    {
        if (!words.StartsWith(Start + "target ", StringComparison.Ordinal)) return null;
        var phrase = words[Start.Length..];
        CopyExceptionsDef? except = null;
        var at = phrase.IndexOf(Except, StringComparison.Ordinal);
        if (at >= 0)
        {
            // A name the card states is not one of this instruction's exceptions.
            except = CopyExceptionPhrase.Read(phrase[(at + Except.Length)..], ownName: "");
            if (except is null || except.Name is not null) return null;
            phrase = phrase[..at];
        }

        if (new TargetPhraseFamily().Read(new Phrase(phrase), Grammar.Engine.Start()) is not { } target || !OnePermanent(target))
            return null;
        return new EffectDef.CreateTokenCopies(new CopiedObject.Target(grammar.DeclareTarget(target)),
            new QuantityDef.Fixed(1), except);
    }

    /// <summary>Whether <paramref name="spell"/> is an instruction this writes.</summary>
    internal static bool Accepts(SpellDef spell) => Write(spell) is not null;

    /// <summary>The words of <paramref name="spell"/>, or null when it has none here.</summary>
    internal static string? Write(SpellDef spell)
    {
        if (spell is not { Targets: [var target], Effect: EffectDef.CreateTokenCopies
            {
                Of: CopiedObject.Target { Slot: 0 }, Count: QuantityDef.Fixed { Value: 1 },
            } copy }
            || !OnePermanent(target)) return null;
        var words = Start + TargetPhraseFamily.Print(target);
        if (copy.Except is not { } except) return words;
        return except.Name is null && CopyExceptionPhrase.Write(except, "") is { } stated ? words + Except + stated : null;
    }

    internal static bool OnePermanent(TargetSpec target) => target is
    {
        Min: 1, Max: 1, Filter: ZoneSelector { Zone: ZoneType.Battlefield },
        Rules: { DistinctFromRequest: null, ControlledByRequest: null },
    };
}
