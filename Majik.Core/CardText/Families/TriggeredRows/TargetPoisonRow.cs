using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>"Target opponent gets a poison counter": the opponent is chosen as the ability is put on the stack (CR 603.3d)
/// and gets the counter as it resolves, if still a legal target (CR 122.1f, 608.2b).</summary>
internal sealed class TargetPoisonRow : TriggerInstructionRow
{
    private const string Words = "target opponent gets a poison counter";

    internal override string Id => "target-poison";

    internal override bool AcceptsEvent(TriggerDef trigger, EffectDef effect, ConditionDef? condition) =>
        trigger is TriggerDef.BecomesTarget;

    internal override bool Records(EffectDef effect) => effect is EffectDef.PutCounters
        { Who: Affected.Target, Count: 1 } poison && poison.Counter == CounterType.Poison;

    internal override bool Matches(EffectDef effect) => Records(effect);

    internal override TriggerOffer Needs(EffectDef effect) => TriggerOffer.None;

    internal override bool Takes(EffectDef effect, IReadOnlyList<TargetSpec> targets) =>
        targets is [var target] && target == TargetSpec.Opponent();

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session) => phrase.Text == Words
        ? new EffectDef.PutCounters(new Affected.Target(session.DeclareTarget(TargetSpec.Opponent())), CounterType.Poison, 1)
        : null;

    internal override string? Render(EffectDef effect, IRenderer renderer) => Records(effect) ? Words : null;

    internal override bool Joins(EffectDef effect) => false;
}
