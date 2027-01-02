using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>How <see cref="OrderedSteps"/> reads and prints one instruction of a line in the frame that asks it. A step may
/// join only when the same words are claimed alone in that frame, so a joined line proves the joining and nothing else.
/// </summary>
internal interface IStepReader
{
    bool ReadsReturnedCreature => false;
    bool ReadsEarlierControlTarget => false;
    /// <summary>The instruction of <paramref name="words"/>, one step, its targets declared in <paramref name="grammar"/>
    /// after those already there; null when the words are not one instruction here.</summary>
    EffectDef? Read(Phrase words, IGrammar grammar);

    /// <summary>The words of <paramref name="step"/>, or null when this reader has none for it.</summary>
    string? Render(EffectDef step, IRenderer renderer);

    /// <summary>Whether <paramref name="step"/>, with the targets declared up to and including its own, may be a step.</summary>
    bool Joins(EffectDef step, IReadOnlyList<TargetSpec> targets);

    /// <summary>Whether a permanent rider may use an earlier step's subject (CR 608.2c).</summary>
    bool ReadsEarlierTargets => false;

    /// <summary>Whether a bare verb may keep the earlier step's target player.</summary>
    bool ReadsEarlierPlayers => false;

    /// <summary>A change that lasts until end of turn, asked for words about an earlier target. Asked alone, not through
    /// every instruction of <see cref="Read"/>, which would cost the pool scan too much.</summary>
    EffectDef? ReadChange(Phrase words, IGrammar grammar) => TurnChangeRows.Read(words, grammar);
}

/// <summary>Steps read by the grammar's effect families, the ones <paramref name="joins"/> says.</summary>
internal sealed class GrammarStepReader(Func<EffectDef, bool> joins) : IStepReader
{
    public EffectDef? Read(Phrase words, IGrammar grammar) => grammar.Read<EffectDef>(NodeKind.Effect, words);

    public string? Render(EffectDef step, IRenderer renderer) => renderer.Render(NodeKind.Effect, step);

    public bool Joins(EffectDef step, IReadOnlyList<TargetSpec> targets) => joins(step);
}
