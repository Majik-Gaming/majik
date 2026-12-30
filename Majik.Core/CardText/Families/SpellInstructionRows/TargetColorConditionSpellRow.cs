using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;

namespace Majik.Core.CardText.Families.SpellInstructionRows;

/// <summary>"Counter target spell if it's blue.", "Destroy target permanent if it's blue.": one instruction on one target,
/// done only if that target has the color as it resolves (CR 105.2, 608.2c). The instruction is read as a spell of its
/// own; the color is no part of the target words (CR 115.1).</summary>
internal sealed class TargetColorConditionSpellRow : SpellInstructionRow
{
    private const string IfItIs = " if it's ";

    private static readonly (string Word, ManaColor Color)[] Colors =
    [
        ("white", ManaColor.White), ("blue", ManaColor.Blue), ("black", ManaColor.Black),
        ("red", ManaColor.Red), ("green", ManaColor.Green),
    ];

    internal const string Partition = "target-color";

    internal override string Id => Partition;

    internal override bool Candidate(string paragraph) => paragraph.Contains(IfItIs, StringComparison.Ordinal);

    internal override bool ReadsLeaning(string paragraph) => Candidate(paragraph);

    internal override EffectDef? Read(Phrase words, IGrammar grammar) => null;

    internal override (SpellDef Spell, string? Self)? ReadSpell(string words, CardEntity face)
    {
        var at = words.LastIndexOf(IfItIs, StringComparison.Ordinal);
        if (at <= 0 || ColorOf(words.AsSpan(at + IfItIs.Length).TrimEnd('.')) is not { } color) return null;
        if (OneLineSpell.Read(words[..at], face) is not { Spell: { Kicked: null, Targets.Count: 1 } spell } read
            || !Takes(spell.Effect)) return null;
        var test = new ConditionDef.TargetIs(0, ObjectFilter.Is(color));
        return (new(spell.Targets, new EffectDef.Conditional(test, spell.Effect)), read.Reading.Self);
    }

    internal override bool Accepts(SpellDef spell) => Parts(spell) is not null;

    internal override string? Render(SpellDef spell)
    {
        if (Parts(spell) is not var (then, word)) return null;
        string? instruction;
        try
        {
            instruction = then is EffectDef.CounterSpell
                ? new CounterSpellRow().Render(new SpellDef(spell.Targets, then))
                : EffectDef.Modal.CreateMode(spell.Targets, then).Text.TrimEnd('.');
        }
        catch (InvalidOperationException) { return null; }

        return instruction is null ? null : $"{SliceInfo.Lower(instruction)}{IfItIs}{word}";
    }

    // The instructions whose one target the printed pronoun can only mean.
    private static bool Takes(EffectDef effect) => effect is EffectDef.CounterSpell { Slot: 0 }
        or EffectDef.Destroy { Who: Affected.Target { Slot: 0 }, OnlyWithManaValue: null }
        or EffectDef.Exile { Who: Affected.Target { Slot: 0 } };

    private static (EffectDef Then, string Color)? Parts(SpellDef spell)
    {
        if (spell is not
            {
                Targets.Count: 1,
                Effect: EffectDef.Conditional { Condition: ConditionDef.TargetIs { Slot: 0 } test, Then: var then },
            } || !Takes(then)) return null;
        foreach (var (word, color) in Colors)
            if (test.What == ObjectFilter.Is(color)) return (then, word);
        return null;
    }

    private static ManaColor? ColorOf(ReadOnlySpan<char> text)
    {
        foreach (var (word, color) in Colors)
            if (text.SequenceEqual(word)) return color;
        return null;
    }
}
