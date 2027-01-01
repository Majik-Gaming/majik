using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

internal sealed class DelayedCombatActionPartition : TriggeredLinePartition
{
    internal const string Name = "delayed-combat-action";
    internal override string Id => Name;

    internal override bool Owns(TriggeredAbilityDef frame) =>
        IsDelay(frame.Effect) || frame is { When: TriggerDef.AttacksSelf, Effect: EffectDef.Instructions { Steps: [_, var last] } }
            && IsDelay(last);

    internal override bool Accepts(TriggeredAbilityDef frame) =>
        Owns(frame) && frame is { If: null, Optional: false } && TriggerProduct.InstructionFor(frame) is not null;

    private static bool IsDelay(EffectDef effect) => effect is EffectDef.DelayedObjectAction
        { Timing: TokenFateTiming.EndOfCombat } or EffectDef.DelayedObjectAction
        { Timing: TokenFateTiming.NextEndStep, Action: TokenFateAction.Sacrifice, Subjects: [Affected.ThisObject] };
}
