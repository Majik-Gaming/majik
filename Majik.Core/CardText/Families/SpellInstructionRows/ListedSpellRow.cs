using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families.SpellInstructionRows;

/// <summary>A row that is a closed list of printed instructions, each with at most one target: any other wording, however near,
/// is no instruction of it.</summary>
internal abstract class ListedSpellRow : SpellInstructionRow
{
    /// <summary>One instruction: its words as the frame gives them, the requirement of its one target or null, and its effect
    /// on a target slot.</summary>
    private protected sealed record Instruction(string Words, TargetSpec? Target, Func<int, EffectDef> Effect)
    {
        internal SpellDef Alone => new(Target is null ? Seq<TargetSpec>.Empty : Seq.Of(Target), Effect(0));
    }

    private protected abstract IReadOnlyList<Instruction> Instructions { get; }

    /// <summary>The requirement a printed target phrase reads as.</summary>
    private protected static TargetSpec Phrased(string phrase, bool exactX = false) =>
        new TargetPhraseFamily().Read(new Phrase(phrase) { ExactX = exactX }, Grammar.Engine.Start())
        ?? throw new InvalidOperationException($"The target phrase '{phrase}' is not read.");

    internal sealed override EffectDef? Read(Phrase words, IGrammar grammar)
    {
        foreach (var instruction in Instructions)
            if (instruction.Words == words.Text)
                return instruction.Effect(instruction.Target is { } target ? grammar.DeclareTarget(target) : 0);
        return null;
    }

    internal sealed override bool Accepts(SpellDef spell)
    {
        foreach (var instruction in Instructions)
            if (instruction.Alone == spell) return true;
        return false;
    }

    internal sealed override string Render(SpellDef spell) => Instructions.First(i => i.Alone == spell).Words;
}
