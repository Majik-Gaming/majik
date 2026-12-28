using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families.SpellInstructionRows;

/// <summary>Announce the permanent targets and phase out the legal picks together (CR 601.2c, 608.2b, 702.26).
/// After a counter instruction, "it" or "they" means its already-announced targets (CR 608.2c).</summary>
internal sealed class PhaseOutSpellRow : SpellInstructionRow
{
    private const string It = ". It phases out";
    private const string They = ". They phase out";

    internal override string Id => "phase-out";
    internal override bool Candidate(string paragraph) => PhaseOutEffectFamily.HasWords(paragraph);
    internal override bool ReadsLeaning(string paragraph) =>
        paragraph.EndsWith(It + ".", StringComparison.Ordinal) || paragraph.EndsWith(They + ".", StringComparison.Ordinal);

    internal override EffectDef? Read(Phrase words, IGrammar grammar)
    {
        var end = words.Text.EndsWith(It, StringComparison.Ordinal) ? It
            : words.Text.EndsWith(They, StringComparison.Ordinal) ? They : null;
        if (end is null) return grammar.Read<EffectDef.PhaseOut>(NodeKind.Effect, words);
        if (grammar.Read<EffectDef.PutCounters>(NodeKind.Effect, words with { Text = words.Text[..^end.Length] })
            is not { Who: Affected.Target { JoinedSource: null } target } counters
            || grammar.Targets[target.Slot].Max > 1 != (end == They)) return null;

        var phase = new EffectDef.PhaseOut(target with { Distributive = end == They, NoEach = end == They });
        return new EffectDef.Instructions(Seq.Of<EffectDef>(counters, phase))
        {
            Joins = Seq.Of(EffectDef.StepJoin.Sentence),
        };
    }

    internal override bool Accepts(SpellDef spell) =>
        Phases(spell.Effect) is { Who: Affected.Target { JoinedSource: null } } phase
        && PhaseOutEffectFamily.Accepts(phase, spell.Targets);

    internal static EffectDef.PhaseOut? Phases(EffectDef effect)
    {
        if (effect is EffectDef.PhaseOut phase) return phase;
        return effect is EffectDef.Instructions
        {
            Steps: [EffectDef.PutCounters { Who: Affected.Target { Slot: var slot, JoinedSource: null } },
                EffectDef.PhaseOut { Who: Affected.Target { JoinedSource: null } target } afterCounters],
            Joins: [EffectDef.StepJoin.Sentence], Subjects.Count: 0,
        } && target.Slot == slot ? afterCounters : null;
    }

    internal override string? Render(SpellDef spell)
    {
        if (spell.Effect is not EffectDef.Instructions { Steps: [var counters, EffectDef.PhaseOut
            { Who: Affected.Target target }] }) return null;

        var session = Grammar.Engine.Start();
        session.UseTargets(spell.Targets);
        return session.Render(NodeKind.Effect, counters) + (target.Distributive ? They : It);
    }
}
