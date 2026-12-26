using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families.SpellInstructionRows;

/// <summary>"Counter target spell." and its kinds of spell (<see cref="StackTargetPhrase"/>): the chosen spell is countered
/// if it is still legal as this resolves (CR 701.6a, 608.2b).</summary>
internal sealed class CounterSpellRow : SpellInstructionRow
{
    private const string Verb = "counter ";

    internal override string Id => "counter";

    internal override bool Candidate(string paragraph) => paragraph.StartsWith("Counter target ", StringComparison.Ordinal);

    internal override EffectDef? Read(Phrase words, IGrammar grammar) =>
        words.Text.StartsWith(Verb, StringComparison.Ordinal) && StackTargetPhrase.Read(words.Text[Verb.Length..]) is { } target
            ? new EffectDef.CounterSpell(grammar.DeclareTarget(target)) : null;

    internal override bool Accepts(SpellDef spell) => spell is { Targets: [var target], Effect: EffectDef.CounterSpell { Slot: 0 } }
        && StackTargetPhrase.Print(target) is { } printed && StackTargetPhrase.Read(printed) == target;

    internal override string Render(SpellDef spell) => Verb + StackTargetPhrase.Print(spell.Targets[0]);
}
