using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

internal sealed class AttackRevealFirstLandRow : TriggerInstructionRow
{
    internal const string Name = "attack-reveal-first-land";
    internal override string Id => Name;

    internal override bool Records(EffectDef effect) => effect is EffectDef.RevealFirstLandTapped;
    internal override bool Matches(EffectDef effect) => Records(effect);
    internal override bool Joins(EffectDef effect) => false;

    internal override bool AcceptsEvent(TriggerDef trigger, EffectDef effect, ConditionDef? condition) =>
        ReadsEvent(trigger, condition);

    internal static bool ReadsEvent(TriggerDef trigger, ConditionDef? condition) =>
        trigger is TriggerDef.AttacksSelf { While: null } && condition is null;
}
