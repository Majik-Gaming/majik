using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families.SpellInstructionRows;

/// <summary>An exile followed by copies of the named permanent (CR 608.2c, 608.2h, 701.13a, 707.2).</summary>
internal sealed class ExileThenCopySpellRow : SpellInstructionRow
{
    internal override string Id => "exile-then-copy";

    internal override bool Candidate(string paragraph) =>
        paragraph.StartsWith("Exile target ", StringComparison.Ordinal) && TokenCopyPhrase.Candidate(paragraph);

    internal override bool ReadsLeaning(string paragraph) => Candidate(paragraph);

    internal override EffectDef? Read(Phrase words, IGrammar grammar)
    {
        if (!words.Text.StartsWith("exile target ", StringComparison.Ordinal)) return null;
        var dot = words.Text.IndexOf(". ", StringComparison.Ordinal);
        if (dot < 0 || !TokenCopyPhrase.Candidate(words.Text)) return null;

        // Prove the whole paragraph before putting slots into the caller's session.
        var exile = words with { Text = words.Text[..dot] };
        var copy = words with { Text = SliceInfo.Lower(words.Text[(dot + 2)..]) };
        var probe = Grammar.Engine.Start(words.Card);
        if (ReadPair(exile, copy, probe) is not { } read || !TokenCopyPhrase.Takes(read.Copy, probe.Targets)) return null;
        return ReadPair(exile, copy, grammar);
    }

    private static EffectDef.ExileThenCopy? ReadPair(Phrase exile, Phrase copy, IGrammar grammar) =>
        new ExileEffectFamily().Read(exile, grammar) is
            { Who: Affected.Target { Distributive: false } target, UntilSourceLeaves: null } step
        && TokenCopyPhrase.ReadAfterExile(copy, grammar, target.Slot) is { } tokens
            ? new(step, tokens) : null;

    internal override bool Accepts(SpellDef spell) =>
        spell.Effect is EffectDef.ExileThenCopy
        {
            ExileStep: { Who: Affected.Target { Distributive: false, JoinedSource: null } target, ForLinked: false, UntilSourceLeaves: null },
            Copy: { Of: CopiedObject.Target copied, Count: QuantityDef.Fixed { Value: 1 } } copy,
        } && target.Slot == copied.Slot && TokenCopyPhrase.Takes(copy, spell.Targets);

    internal override string? Render(SpellDef spell)
    {
        var step = (EffectDef.ExileThenCopy)spell.Effect;
        var session = Grammar.Engine.Start();
        session.UseTargets([.. spell.Targets]);
        return TokenCopyPhrase.WriteAfterExile(step.Copy, session.Target) is { } copy
            ? new ExileEffectFamily().Render(step.ExileStep, session) + ". " + SliceInfo.Sentence(copy) : null;
    }
}
