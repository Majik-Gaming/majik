using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>
/// Two or more instructions joined in one sentence or two, done in printed order (CR 608.2c): each is a row of its own that
/// may be joined (<see cref="TriggerInstructionRow.Joins"/>), and at most one of them takes a target. With that target
/// illegal none of them happens (CR 608.2b); with none chosen for "up to one" the others do. "You may" before them is not
/// proved.
/// </summary>
internal sealed class JoinedRow : TriggerInstructionRow
{
    internal override string Id => "joined";

    internal override bool Records(EffectDef effect) => effect is EffectDef.Instructions;

    internal override bool Matches(EffectDef effect) => effect is EffectDef.Instructions joined && joined.Steps.All(MayJoin);

    // A joined effect is no step of another.
    private static bool MayJoin(EffectDef step) => step is not EffectDef.Instructions
        && (TriggerProduct.InstructionOf(step) is { } row ? row.Joins(step) : JoinsWithoutARow(step));

    // Discard and mill have no row of one instruction: a lone line of one is another reader's.
    private static bool JoinsWithoutARow(EffectDef step) => step is EffectDef.Discard or EffectDef.Mill
        && OrderedSteps.Independent(step);

    internal override bool Takes(EffectDef effect, IReadOnlyList<TargetSpec> targets)
    {
        EffectDef? targeted = null;
        foreach (var step in ((EffectDef.Instructions)effect).Steps)
        {
            if (TriggerProduct.InstructionOf(step)?.Takes(step, []) ?? true) continue;
            if (targeted is not null) return false;
            targeted = step;
        }

        return targeted is null ? targets.Count == 0 : TriggerProduct.InstructionOf(targeted)!.Takes(targeted, targets);
    }

    internal override TriggerOffer Needs(EffectDef effect)
    {
        var joined = (EffectDef.Instructions)effect;
        var needs = TriggerOffer.None;
        for (var i = 0; i < joined.Steps.Count; i++)
        {
            var step = joined.Steps[i];
            var asks = TriggerProduct.InstructionOf(step)?.Needs(step) ?? TriggerOffer.None;
            // The preceding sentence supplied "it". The source still has to be a permanent (CR 400.7).
            if (i > 0 && joined.Joins[i - 1] == EffectDef.StepJoin.Sentence
                && joined.Steps[i - 1].NextReferent == Referent.Source)
                asks &= ~TriggerOffer.It;
            needs |= asks;
        }
        return needs;
    }

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session) => OrderedSteps.Read(phrase, session, Steps);

    internal override string? Render(EffectDef effect, IRenderer renderer) =>
        OrderedSteps.Render((EffectDef.Instructions)effect, renderer, Steps);

    private static readonly IStepReader Steps = new RowStepReader();

    // A step by the words a row reads for itself ("create a token that's a copy of this creature"), else by the grammar's.
    private sealed class RowStepReader : IStepReader
    {
        // A step is no join or choice of its own, so neither is asked for one: the whole phrase is a piece too.
        private static readonly IReadOnlyList<TriggerInstructionRow> Single =
            [.. TriggerProduct.Instructions.Where(row => row is not JoinedRow and not InsteadIfRow)];

        public EffectDef? Read(Phrase words, IGrammar grammar) =>
            (grammar is Grammar.Session session ? TriggerProduct.ReadOwnWords(words, session, Single) : null)
            ?? grammar.Read<EffectDef>(NodeKind.Effect, words);

        public string? Render(EffectDef step, IRenderer renderer) =>
            TriggerProduct.RenderOwnWords(step, renderer) ?? renderer.Render(NodeKind.Effect, step);

        public bool Joins(EffectDef step, IReadOnlyList<TargetSpec> targets) => MayJoin(step);
    }
}
