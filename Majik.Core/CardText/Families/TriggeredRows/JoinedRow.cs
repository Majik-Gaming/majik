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

    // Discard, mill, scry, surveil and creature tokens have no row of one instruction: a lone line of one is another reader's.
    private static bool JoinsWithoutARow(EffectDef step) => step is EffectDef.Discard or EffectDef.Mill
        or EffectDef.LibraryLook or EffectDef.CreateCreatureTokens && OrderedSteps.Independent(step);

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

    internal override TriggerOffer Needs(EffectDef effect) => ((EffectDef.Instructions)effect).Steps.Aggregate(
        TriggerOffer.None, (needs, step) => needs | (TriggerProduct.InstructionOf(step)?.Needs(step) ?? TriggerOffer.None));

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session) => OrderedSteps.Read(phrase, session, MayJoin);

    internal override string? Render(EffectDef effect, IRenderer renderer) =>
        OrderedSteps.Render((EffectDef.Instructions)effect, renderer);
}
