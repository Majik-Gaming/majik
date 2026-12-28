using System.Text.RegularExpressions;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>
/// "exile target creature, then return it to the battlefield under its owner's control", and the two ways the words put
/// the return at the beginning of the next end step (CR 406.1, 603.7a, 701.13a). The one reader and writer of the phrase
/// for every frame: the words name one card or several as the exiled targets are one or several, and a "+1/+1 counter"
/// is read for one card only. Another return (transformed, tapped and attacking, under an opponent's control, at an
/// upkeep) and a following sentence are not this phrase.
/// </summary>
internal static class ExileReturnPhrase
{
    private const string Then = ", then return ";
    private const string Sentence = ". Return ";
    private const string Ahead = ". At the beginning of the next end step, return ";
    private const string Late = " at the beginning of the next end step";
    private const string Counter = " with a +1/+1 counter on it";

    private static readonly Regex Words = new(
        @"^exile (?<targets>[^.]+?)(?<join>, then return |\. Return |\. At the beginning of the next end step, return )"
        + @"(?<noun>it|that card|them|those cards|the exiled cards) to the battlefield(?<tapped> tapped)?"
        + @" under (?<control>its owner's|their owner's|their owners'|your) control"
        + @"(?<with> with a \+1/\+1 counter on it)?(?<late> at the beginning of the next end step)?$",
        RegexOptions.CultureInvariant);

    /// <summary>The instruction of <paramref name="words"/>, its target declared in <paramref name="grammar"/>, or null.</summary>
    internal static EffectDef.ExileThenReturn? Read(Phrase words, IGrammar grammar)
    {
        if (!words.Text.StartsWith("exile ", StringComparison.Ordinal)) return null;
        var match = Words.Match(words.Text);
        if (!match.Success) return null;
        var join = match.Groups["join"].Value;
        var late = match.Groups["late"].Success;
        if (late != (join == Sentence)) return null;
        if (RemovalPhrase.Read(words, match.Groups["targets"].Value, grammar) is not { } who) return null;
        var control = match.Groups["control"].Value;
        return new EffectDef.ExileThenReturn(who, join == Then ? ReturnTime.Now : ReturnTime.NextEndStep,
            control == "your" ? ReturnedUnder.You : ReturnedUnder.Owner)
        {
            Tapped = match.Groups["tapped"].Success,
            With = match.Groups["with"].Success ? (CounterType.PlusOnePlusOne, 1) : null,
            Noun = match.Groups["noun"].Value switch
            {
                "it" => ReturnNoun.It,
                "that card" => ReturnNoun.ThatCard,
                "them" => ReturnNoun.Them,
                "those cards" => ReturnNoun.ThoseCards,
                _ => ReturnNoun.TheExiledCards,
            },
            TimeFirst = join == Ahead,
            OwnersPlural = control == "their owners'",
        };
    }

    /// <summary>The words of <paramref name="effect"/> over the targets of <paramref name="renderer"/>, or null for one
    /// that no words say: a noun that disagrees with the number of targets, another counter, a time first that is now.</summary>
    internal static string? Write(EffectDef.ExileThenReturn effect, IRenderer renderer)
    {
        if (effect.Who is not Affected.Target { JoinedSource: null } target
            || renderer.Target(target.Slot) is not { } spec || target.Distributive != spec.Max > 1) return null;
        var several = spec.Max > 1;
        var noun = effect.Noun switch
        {
            ReturnNoun.It => several ? null : "it",
            ReturnNoun.ThatCard => several ? null : "that card",
            ReturnNoun.Them => several ? "them" : null,
            ReturnNoun.ThoseCards => several ? "those cards" : null,
            _ => several ? "the exiled cards" : null,
        };
        var later = effect.When == ReturnTime.NextEndStep;
        if (noun is null || (effect.TimeFirst && !later) || (effect.With is { } with
            && (several || with != (CounterType.PlusOnePlusOne, 1))) || (effect.OwnersPlural && (!several || effect.Under == ReturnedUnder.You)))
            return null;
        var control = effect.Under == ReturnedUnder.You ? "your"
            : !several ? "its owner's" : effect.OwnersPlural ? "their owners'" : "their owner's";
        var join = !later ? Then : effect.TimeFirst ? Ahead : Sentence;
        return $"exile {renderer.Render(NodeKind.Filter, spec)}{join}{noun} to the battlefield{(effect.Tapped ? " tapped" : "")}"
            + $" under {control} control{(effect.With is null ? "" : Counter)}{(later && !effect.TimeFirst ? Late : "")}";
    }
}
