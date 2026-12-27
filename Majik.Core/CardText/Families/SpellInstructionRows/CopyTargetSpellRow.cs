using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Services;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families.SpellInstructionRows;

/// <summary>Copy an instant or sorcery, optionally bounded by its stack mana value (CR 202.3e, 707.10c).</summary>
internal sealed class CopyTargetSpellRow : SpellInstructionRow
{
    private const string Verb = "copy ";
    private const string Subject = "target instant or sorcery spell";
    internal const string Copy = Verb + Subject;
    internal const string Retarget = ". You may choose new targets for the copy";
    private static readonly TargetSpec Unbounded = StackTargetPhrase.ReadSpell(Subject)!;
    private static readonly ObjectFilter InstantOrSorcery = ObjectFilter.Is(CardType.Instant) | ObjectFilter.Is(CardType.Sorcery);

    internal override string Id => "copy-target-spell";

    internal override bool Candidate(string paragraph) => paragraph.StartsWith("Copy target instant or sorcery spell",
        StringComparison.Ordinal);

    internal override EffectDef? Read(Phrase words, IGrammar grammar) => Read(words.Text, "", grammar);

    internal static EffectDef.CopySpell? Read(string words, string continuation, IGrammar grammar)
    {
        if (!words.StartsWith(Copy, StringComparison.Ordinal)) return null;
        var policy = words.EndsWith(Retarget, StringComparison.Ordinal) ? SpellCopyTargetPolicy.MayChooseNew : SpellCopyTargetPolicy.Keep;
        var length = words.Length - (policy == SpellCopyTargetPolicy.MayChooseNew ? Retarget.Length : 0);
        var targetWords = words.AsSpan(Verb.Length, length - Verb.Length);
        if (!targetWords.EndsWith(continuation, StringComparison.Ordinal)) return null;
        targetWords = targetWords[..(targetWords.Length - continuation.Length)];

        var target = targetWords.SequenceEqual(Subject) ? Unbounded
            : continuation.Length == 0 ? StackTargetPhrase.ReadSpell(targetWords.ToString()) : null;
        return target is { } spec && Takes(spec)
            ? new EffectDef.CopySpell(new SpellCopySubject.Target(grammar.DeclareTarget(spec)), policy) : null;
    }

    internal override bool Accepts(SpellDef spell) =>
        spell is { Targets: [var target], Effect: EffectDef.CopySpell { Subject: SpellCopySubject.Target { Slot: 0 } } }
        && Takes(target);

    internal static bool TakesUnbounded(TargetSpec target) => target == Unbounded;

    private static bool Takes(TargetSpec target) => TakesUnbounded(target)
        || target.Filter is SpellSelector { Filter: ObjectFilter.And(var kinds, ObjectFilter.SpellManaValue { Value: >= 0, AtLeast: false }) }
        && kinds == InstantOrSorcery && StackTargetPhrase.Print(target) == target.Description;

    internal override string? Render(SpellDef spell) => Print(spell.Targets[0], (EffectDef.CopySpell)spell.Effect);

    internal static string? Print(TargetSpec target, EffectDef.CopySpell effect, string continuation = "") =>
        StackTargetPhrase.Print(target) is { } printed ? Verb + printed + continuation
            + (effect.Policy == SpellCopyTargetPolicy.MayChooseNew ? Retarget : "") : null;
}
