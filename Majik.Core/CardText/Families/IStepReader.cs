using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>How <see cref="OrderedSteps"/> reads and prints one instruction of a line in the frame that asks it. A step may
/// join only when the same words are claimed alone in that frame, so a joined line proves the joining and nothing else.
/// </summary>
internal interface IStepReader
{
    /// <summary>The instruction of <paramref name="words"/>, one step, its targets declared in <paramref name="grammar"/>
    /// after those already there; null when the words are not one instruction here.</summary>
    EffectDef? Read(Phrase words, IGrammar grammar);

    /// <summary>The words of <paramref name="step"/>, or null when this reader has none for it.</summary>
    string? Render(EffectDef step, IRenderer renderer);

    /// <summary>Whether <paramref name="step"/>, with the targets declared up to and including its own, may be a step.</summary>
    bool Joins(EffectDef step, IReadOnlyList<TargetSpec> targets);
}

/// <summary>Steps read by the grammar's effect families, the ones <paramref name="joins"/> says.</summary>
internal sealed class GrammarStepReader(Func<EffectDef, bool> joins) : IStepReader
{
    public EffectDef? Read(Phrase words, IGrammar grammar) => grammar.Read<EffectDef>(NodeKind.Effect, words);

    public string? Render(EffectDef step, IRenderer renderer) => renderer.Render(NodeKind.Effect, step);

    public bool Joins(EffectDef step, IReadOnlyList<TargetSpec> targets) => joins(step);
}
