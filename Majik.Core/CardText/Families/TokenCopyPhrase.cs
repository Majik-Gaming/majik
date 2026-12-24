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
    private const string Except = ", except ";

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

    private static bool OnePermanent(TargetSpec target) => target is
    {
        Min: 1, Max: 1, Filter: ZoneSelector { Zone: ZoneType.Battlefield },
        Rules: { DistinctFromRequest: null, ControlledByRequest: null },
    };
}
