using Majik.Core.Definitions;
using Majik.Core.Services;

namespace Majik.Core.CardText.Families.SpellInstructionRows;

/// <summary>One target instant or sorcery spell, with the optional retarget sentence (CR 115.1a, 707.10c).</summary>
internal sealed class CopyTargetSpellRow : SpellInstructionRow
{
    private const string Verb = "copy ";
    private const string Subject = "target instant or sorcery spell";
    private const string Retarget = ". You may choose new targets for the copy";

    internal override string Id => "copy-target-spell";

    internal override bool Candidate(string paragraph) => paragraph.StartsWith("Copy target instant or sorcery spell",
        StringComparison.Ordinal);

    internal override EffectDef? Read(Phrase words, IGrammar grammar)
    {
        var policy = words.Text.EndsWith(Retarget, StringComparison.Ordinal) ? SpellCopyTargetPolicy.MayChooseNew : SpellCopyTargetPolicy.Keep;
        var instruction = policy == SpellCopyTargetPolicy.MayChooseNew ? words.Text[..^Retarget.Length] : words.Text;
        return instruction == Verb + Subject && StackTargetPhrase.Read(Subject) is { } spec
            ? new EffectDef.CopySpell(new SpellCopySubject.Target(grammar.DeclareTarget(spec)), policy) : null;
    }

    internal override bool Accepts(SpellDef spell) =>
        spell is { Targets: [var target], Effect: EffectDef.CopySpell { Subject: SpellCopySubject.Target { Slot: 0 } } }
        && StackTargetPhrase.Print(target) == Subject && StackTargetPhrase.Read(Subject) == target;

    internal override string Render(SpellDef spell) => Verb + Subject
        + (spell.Effect is EffectDef.CopySpell { Policy: SpellCopyTargetPolicy.MayChooseNew } ? Retarget : "");
}
