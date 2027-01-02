using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>The one reader and writer for a token copy (CR 111.2, 608.2h, 707.2, 707.9).
/// Its creator is independent of the object being copied and of the resolving object's controller.</summary>
internal static class TokenCopyPhrase
{
    internal const string Start = "create a token that's a copy of ";
    private const string One = "a token that's a copy of ";
    private const string Two = "two tokens that are copies of ";
    private const string TwoTapped = "two tapped tokens that are copies of ";
    private const string Except = ", except ";
    private const string It = "it";

    private static readonly string[] That =
        ["that artifact", "that creature", "that enchantment", "that land", "that permanent"];

    private static readonly string[] This =
        ["this artifact", "this creature", "this enchantment", "this land", "this permanent", "this Equipment", "this Vehicle"];

    internal static bool Candidate(string words) =>
        words.Contains("a token that's a copy of ", StringComparison.Ordinal)
        || words.Contains(Two, StringComparison.Ordinal)
        || words.Contains(TwoTapped, StringComparison.Ordinal);

    internal static EffectDef.CreateTokenCopies? ReadTriggered(Phrase phrase, IGrammar grammar) =>
        Read(phrase, grammar, references: true);

    /// <summary>"Create a token that's a copy of this creature, ... Exile that token at the beginning of the next end
    /// step.": a copy of the source with a delayed instruction about the token (CR 603.7c, 707.2).</summary>
    internal static EffectDef.CreateTokenCopies? ReadSelfWithFate(Phrase phrase, IGrammar grammar)
    {
        var words = SliceInfo.Lower(phrase.Text);
        if (!TokenFateWords.MayHaveFate(words) || TokenFateWords.Read(ref words) is not { } fate || !fate.MatchesNumber(singular: true))
            return null;
        return ReadTriggered(phrase with { Text = words }, grammar)
            is { Of: CopiedObject.ThisObject, Creator: null, Count: QuantityDef.Fixed { Value: 1 } } copy
            ? copy with { Fate = fate } : null;
    }

    internal static string? WriteSelfWithFate(EffectDef.CreateTokenCopies copy) =>
        copy is { Of: CopiedObject.ThisObject, Creator: null, Count: QuantityDef.Fixed { Value: 1 }, Fate: { } fate }
        && fate.MatchesNumber(singular: true)
        && Write(copy, static _ => throw new InvalidOperationException("A copy of the source has no target."), exiled: false)
            is { } words ? $"{words}. {fate.Sentence}" : null;

    internal static EffectDef.CreateTokenCopies? Read(string words, IGrammar grammar) =>
        Read(new Phrase(words), grammar);

    internal static EffectDef.CreateTokenCopies? ReadAfterExile(Phrase phrase, IGrammar grammar, int originalSlot) =>
        Read(phrase, grammar, exiledSlot: originalSlot);

    private static EffectDef.CreateTokenCopies? Read(Phrase phrase, IGrammar grammar, bool references = false, int? exiledSlot = null)
    {
        var words = phrase.Text;
        if (!Candidate(words)) return null;
        var verb = words.IndexOf("create", StringComparison.Ordinal);
        if (verb < 0 || verb > 0 && words[verb - 1] != ' ') return null;
        var subject = verb == 0 ? "" : words[..(verb - 1)];
        var (kind, playerTarget) = subject switch
        {
            "" => ((CopyCreatorKind?)null, (TargetSpec?)null),
            "you" => (CopyCreatorKind.You, null),
            "each player" => (CopyCreatorKind.EachPlayer, null),
            "each opponent" => (CopyCreatorKind.EachOpponent, null),
            "each other player" => (CopyCreatorKind.EachOtherPlayer, null),
            "each player other than its controller" => (CopyCreatorKind.EachExceptOriginalController, null),
            "its controller" => (CopyCreatorKind.OriginalController, null),
            "target player" => (CopyCreatorKind.Target, TargetSpec.Player()),
            "target opponent" => (CopyCreatorKind.TargetOpponent, TargetSpec.Opponent()),
            _ when That.Any(reference => subject == reference + "'s controller") => (CopyCreatorKind.NamedOriginalController, null),
            _ => ((CopyCreatorKind?)null, (TargetSpec?)null),
        };
        if (verb > 0 && kind is null) return null;
        var create = kind is null or CopyCreatorKind.You ? "create " : "creates ";
        if (!words.AsSpan(verb).StartsWith(create, StringComparison.Ordinal)) return null;
        var text = words[(verb + create.Length)..];
        var twoTapped = references && text.StartsWith(TwoTapped, StringComparison.Ordinal);
        var count = text.StartsWith(One, StringComparison.Ordinal) ? 1
            : twoTapped || references && text.StartsWith(Two, StringComparison.Ordinal) ? 2 : 0;
        if (count == 0) return null;
        var rest = text[(count == 1 ? One.Length : twoTapped ? TwoTapped.Length : Two.Length)..];
        CopyExceptionsDef? except = null;
        var at = rest.IndexOf(Except, StringComparison.Ordinal);
        if (at >= 0)
        {
            except = CopyExceptionPhrase.Read(rest[(at + Except.Length)..], ownName: "");
            if (except is null || except.Name is not null) return null;
            rest = rest[..at];
        }

        TargetSpec? originalTarget = null;
        CopiedObject? copied = null;
        if (exiledSlot is { } slot)
        {
            if (rest != It || kind == CopyCreatorKind.NamedOriginalController) return null;
            copied = new CopiedObject.Target(slot);
        }
        else if (rest.StartsWith("target ", StringComparison.Ordinal) || references && rest.StartsWith("another target ", StringComparison.Ordinal))
        {
            if (new TargetPhraseFamily().Read(new Phrase(rest), Grammar.Engine.Start()) is not { } target
                || !OnePermanent(target)) return null;
            originalTarget = target;
        }
        else if (!references) return null;
        else if (rest == It)
            copied = phrase.Referent is Referent.Source or Referent.DepartedSource
                ? new CopiedObject.ThisObject(It) : new CopiedObject.TriggeringPermanent(It);
        else if (That.Contains(rest))
            copied = new CopiedObject.TriggeringPermanent(rest);
        else if (This.Contains(rest) || phrase.Card is { } card && SelfReference.IsWholeReference(rest, card))
            copied = new CopiedObject.ThisObject(rest);
        else return null;

        if (twoTapped && (kind is not null || except is not null || copied is not CopiedObject.ThisObject)
            || kind == CopyCreatorKind.NamedOriginalController && subject != rest + "'s controller"
            || !ItsIsTheOriginal(kind, copied, exiledSlot is not null)) return null;
        // In the printed order, so target-player and target-permanent slots work even when they are different targets.
        var creatorSlot = playerTarget is null ? (int?)null : grammar.DeclareTarget(playerTarget);
        return new EffectDef.CreateTokenCopies(copied ?? new CopiedObject.Target(grammar.DeclareTarget(originalTarget!)),
            new QuantityDef.Fixed(count), except)
        {
            Creator = kind is { } named ? new CopyCreator(named, creatorSlot) : null,
            EntersTapped = twoTapped,
        };
    }

    internal static string? WriteTriggered(EffectDef effect, Func<int, TargetSpec> target) =>
        effect is EffectDef.CreateTokenCopies copy ? Write(copy, target, exiled: false) : null;

    internal static bool Accepts(SpellDef spell) => Write(spell) is not null;

    internal static string? Write(SpellDef spell) =>
        spell is { Effect: EffectDef.CreateTokenCopies { Of: CopiedObject.Target, Count: QuantityDef.Fixed { Value: 1 } } copy }
        && Takes(copy, spell.Targets) ? Write(copy, slot => spell.Targets[slot], exiled: false) : null;

    internal static string? WriteAfterExile(EffectDef.CreateTokenCopies copy, Func<int, TargetSpec> target) =>
        Write(copy, target, exiled: true);

    internal static bool Takes(EffectDef.CreateTokenCopies copy, IReadOnlyList<TargetSpec> targets)
    {
        var player = copy.Creator?.Slot;
        var original = (copy.Of as CopiedObject.Target)?.Slot;
        if (targets.Count != (player is null ? 0 : 1) + (original is null ? 0 : 1)) return false;
        if (player is { } recipient && ((uint)recipient >= (uint)targets.Count || original == recipient
            || !IsPlayerTarget(targets[recipient]))) return false;
        return original is not { } source || (uint)source < (uint)targets.Count && OnePermanent(targets[source]);
    }

    // CR 608.2h: "its controller" is the original's only where "its" names the original: what was just exiled, "it", or what the
    // event named. Beside a target or the source it is another object, whose controller this instruction doesn't hold.
    private static bool ItsIsTheOriginal(CopyCreatorKind? creator, CopiedObject? copied, bool exiled) =>
        creator is not (CopyCreatorKind.OriginalController or CopyCreatorKind.EachExceptOriginalController)
        || exiled || copied is CopiedObject.TriggeringPermanent or CopiedObject.ThisObject { PrintedReference: It };

    private static bool IsPlayerTarget(TargetSpec spec) => spec == TargetSpec.Player() || spec == TargetSpec.Opponent();

    private static string? Write(EffectDef.CreateTokenCopies copy, Func<int, TargetSpec> target, bool exiled)
    {
        if (copy.Count is not QuantityDef.Fixed { Value: 1 or 2 } count) return null;
        var copied = copy.Of switch
        {
            CopiedObject.Target when exiled => It,
            CopiedObject.Target chosen => OnePermanent(target(chosen.Slot)) ? TargetPhraseFamily.Print(target(chosen.Slot)) : null,
            CopiedObject.ThisObject self => self.PrintedReference,
            CopiedObject.TriggeringPermanent named => named.Words,
            _ => null,
        };
        if (copied is null || !ItsIsTheOriginal(copy.Creator?.Kind, copy.Of, exiled)) return null;
        var start = copy.Creator switch
        {
            null => "create ",
            { Kind: CopyCreatorKind.You } => "you create ",
            { Kind: CopyCreatorKind.EachPlayer } => "each player creates ",
            { Kind: CopyCreatorKind.EachOpponent } => "each opponent creates ",
            { Kind: CopyCreatorKind.EachOtherPlayer } => "each other player creates ",
            { Kind: CopyCreatorKind.EachExceptOriginalController } => "each player other than its controller creates ",
            { Kind: CopyCreatorKind.OriginalController } => "its controller creates ",
            { Kind: CopyCreatorKind.NamedOriginalController } when That.Contains(copied) => copied + "'s controller creates ",
            { Kind: CopyCreatorKind.Target, Slot: { } slot } when target(slot) == TargetSpec.Player() => "target player creates ",
            { Kind: CopyCreatorKind.TargetOpponent, Slot: { } slot } when target(slot) == TargetSpec.Opponent() => "target opponent creates ",
            _ => null,
        };
        if (start is null) return null;
        if (copy.EntersTapped && copy is not { Of: CopiedObject.ThisObject, Creator: null, Except: null } || copy.EntersTapped && count.Value != 2)
            return null;
        var words = start + (count.Value == 1 ? One : copy.EntersTapped ? TwoTapped : Two) + copied;
        if (copy.Except is not { } except) return words;
        if (except.Name is not null || CopyExceptionPhrase.Write(except, "") is not { } stated) return null;
        // Where "it" has just named the original, the exception is of "the token" (Miirym's words).
        if (copy.Of is CopiedObject.TriggeringPermanent { Words: It })
            stated = stated.Replace("it has ", "the token has ", StringComparison.Ordinal)
                .Replace("it isn't ", "the token isn't ", StringComparison.Ordinal);
        return words + Except + stated;
    }

    internal static bool OnePermanent(TargetSpec target) => target is
    {
        Min: 1, Max: 1, Filter: ZoneSelector { Zone: ZoneType.Battlefield },
        Rules: { DistinctFromRequest: null, ControlledByRequest: null },
    };
}
