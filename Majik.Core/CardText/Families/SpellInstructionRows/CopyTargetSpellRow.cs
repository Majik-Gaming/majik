using Majik.Core.Definitions;
using Majik.Core.Services;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families.SpellInstructionRows;

/// <summary>One target instant or sorcery spell, with the optional retarget sentence (CR 115.1a, 707.10c).</summary>
internal sealed class CopyTargetSpellRow : SpellInstructionRow
{
    private const string Verb = "copy ";
    private const string Subject = "target instant or sorcery spell";
    internal const string Copy = Verb + Subject;
    internal const string Retarget = ". You may choose new targets for the copy";

    internal override string Id => "copy-target-spell";

    internal override bool Candidate(string paragraph) => paragraph.StartsWith("Copy target instant or sorcery spell",
        StringComparison.Ordinal);

    internal override EffectDef? Read(Phrase words, IGrammar grammar)
    {
        var text = words.Text;
        if (!text.StartsWith(Copy, StringComparison.Ordinal)) return null;
        var retarget = text.EndsWith(Retarget, StringComparison.Ordinal);
        var subject = retarget ? text[Verb.Length..^Retarget.Length] : text[Verb.Length..];
        return StackTargetPhrase.Read(subject) is { } target && (Takes(target) || TakesAtMost(target))
            ? new EffectDef.CopySpell(new SpellCopySubject.Target(grammar.DeclareTarget(target)),
                retarget ? SpellCopyTargetPolicy.MayChooseNew : SpellCopyTargetPolicy.Keep)
            : null;
    }

    internal static EffectDef.CopySpell? Read(string words, string continuation, IGrammar grammar)
    {
        if (!words.StartsWith(Copy, StringComparison.Ordinal)) return null;
        var policy = words.EndsWith(Retarget, StringComparison.Ordinal) ? SpellCopyTargetPolicy.MayChooseNew : SpellCopyTargetPolicy.Keep;
        var length = words.Length - (policy == SpellCopyTargetPolicy.MayChooseNew ? Retarget.Length : 0);
        return length == Copy.Length + continuation.Length
            && words.AsSpan(Copy.Length, continuation.Length).SequenceEqual(continuation)
            && StackTargetPhrase.Read(Subject) is { } spec
            ? new EffectDef.CopySpell(new SpellCopySubject.Target(grammar.DeclareTarget(spec)), policy) : null;
    }

    internal override bool Accepts(SpellDef spell) =>
        spell is { Targets: [var target], Effect: EffectDef.CopySpell { Subject: SpellCopySubject.Target { Slot: 0 } } }
        && (Takes(target) || TakesAtMost(target));

    internal static bool Takes(Targeting.TargetSpec target) =>
        StackTargetPhrase.Print(target) == Subject && StackTargetPhrase.Read(Subject) == target;

    private static bool TakesAtMost(TargetSpec target) =>
        target.Filter is SpellSelector { Filter: ObjectFilter.And(_, ObjectFilter.SpellManaValue { Value: >= 0, AtLeast: false }) }
        && StackTargetPhrase.Print(target) is { } printed && printed.StartsWith(Subject + " with mana value ", StringComparison.Ordinal)
        && StackTargetPhrase.Read(printed) == target;

    internal override string Render(SpellDef spell) => Verb + StackTargetPhrase.Print(spell.Targets[0])
        + (((EffectDef.CopySpell)spell.Effect).Policy == SpellCopyTargetPolicy.MayChooseNew ? Retarget : "");

    internal static string Print(EffectDef.CopySpell effect, string continuation = "") => Copy + continuation
        + (effect.Policy == SpellCopyTargetPolicy.MayChooseNew ? Retarget : "");
}
