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

    internal override bool Matches(EffectDef effect) => effect is EffectDef.Instructions joined
        && (IsCounterThenTokens(joined) || IsLifeThenOptionalReturn(joined)
            || joined.Steps.All(step => step is not EffectDef.ReturnFromGraveyard && MayJoinIndependently(step)));

    // CR 608.2b–d: one target declaration for the ability and a separate choice for its second step.
    internal static bool IsLifeThenOptionalReturn(EffectDef effect) => effect is EffectDef.Instructions
    {
        Joins: [EffectDef.StepJoin.And],
        Steps: [EffectDef.GainLife { Amount: QuantityDef.Fixed { Value: > 0 } },
            EffectDef.ReturnFromGraveyard { MayReturn: true, To: ReturnTo.Hand,
                Who: Affected.Target { Slot: 0, Distributive: false, JoinedSource: null } }],
    };

    internal override bool AcceptsEvent(TriggerDef trigger, EffectDef effect, ConditionDef? condition) =>
        !IsLifeThenOptionalReturn(effect)
        || trigger is TriggerDef.AttachedCreatureHitsAPlayer { Attachment: Attachment.Equipped } && condition is null;

    // CR 608.2c: count the same marker after placing it. Other joins keep their independent steps.
    internal static bool IsCounterThenTokens(EffectDef effect) => effect is EffectDef.Instructions
    {
        Joins: [EffectDef.StepJoin.SentenceThen],
        Steps: [EffectDef.PutCounters put, EffectDef.CreateCreatureTokens { Count: QuantityDef.SourceCounters count } tokens],
    } && SourceCountersRow.IsMarkerPlacement(put) && CreatureTokensRow.CountsSourceCounters(tokens)
        && put.Counter == count.Counter;

    // CR 608.2c, 611.2c: take the group after the draw, even when that draw is replaced or prevented.
    internal static bool IsDrawThenGroupPump(EffectDef effect) => effect is EffectDef.Instructions
    {
        Joins: [EffectDef.StepJoin.CommaThen],
        Steps: [EffectDef.Draw { Count: QuantityDef.Fixed }, var pump],
    } && IsGroupPump(pump);

    private static bool IsGroupPump(EffectDef effect) =>
        effect is EffectDef.ModifyPt && TurnChangeRows.Of(effect) is { Who: Affected.Each, Power: >= 0, Toughness: >= 0 };

    // A joined effect is no step of another.
    private static bool MayJoinIndependently(EffectDef step) => step is not EffectDef.Instructions
        && (step is EffectDef.Conditional conditional
            ? MayJoinIndependently(conditional.Then)
            : step is EffectDef.PlayersDraw { Who: Drawers.TriggeringPlayer, Count: QuantityDef.Fixed, CountedByDrawer: false }
                or EffectDef.DealDamage { Recipient: Affected.TriggeringPlayer, Amount: QuantityDef.Fixed, Dealer: null }
                || (TriggerProduct.InstructionOf(step) is { } row ? row.Joins(step) : JoinsWithoutARow(step)));

    // Discard, mill and source markers have other readers for their standalone lines.
    private static bool JoinsWithoutARow(EffectDef step) =>
        step is EffectDef.Discard or EffectDef.Mill && OrderedSteps.Independent(step)
        || SourceCountersRow.IsMarkerPlacement(step);

    internal override bool Takes(EffectDef effect, IReadOnlyList<TargetSpec> targets)
    {
        if (IsLifeThenOptionalReturn(effect))
            return targets is [var target] && GraveyardTargetPhrase.Print(target)
                == "up to one target creature card from your graveyard";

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
        if (IsCounterThenTokens(joined)) return TriggerOffer.SourcePermanent | TriggerOffer.NewToken;
        var needs = TriggerOffer.None;
        var it = Referent.None;
        foreach (var step in joined.Steps)
        {
            var instruction = step;
            var asks = TriggerOffer.None;
            if (step is EffectDef.Conditional conditional)
            {
                instruction = conditional.Then;
                if (conditional.Condition.AsksTheEventObject) asks |= TriggerOffer.Player;
                if (conditional.Condition is ConditionDef.SelfCounterThreshold) asks |= TriggerOffer.SourcePermanent | TriggerOffer.It;
            }
            asks |= TriggerProduct.InstructionOf(instruction)?.Needs(instruction)
                ?? (SourceCountersRow.IsMarkerPlacement(instruction) ? TriggerOffer.SourcePermanent : TriggerOffer.None);
            // An earlier step said what "it" is, not the event. The source still has to be a permanent (CR 400.7).
            if (it == Referent.Source) asks &= ~TriggerOffer.It;
            needs |= asks;
            it = OrderedSteps.Antecedent(step, it);
        }
        return needs;
    }

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session)
    {
        var before = session.Targets.Count;
        if (OrderedSteps.Read(phrase, session, Steps) is { } joined
            && (Matches(joined) || IsDrawThenGroupPump(joined))) return joined;
        // A refused combination must leave the next reader's target slots alone.
        if (session.Targets.Count != before) session.UseTargets(session.Targets.Take(before).ToArray());
        return null;
    }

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

        public bool Joins(EffectDef step, IReadOnlyList<TargetSpec> targets) => MayJoinIndependently(step)
            || IsGroupPump(step) || CreatureTokensRow.CountsSourceCounters(step);
    }
}
