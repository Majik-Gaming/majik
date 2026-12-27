using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

internal sealed class CasterConditionRow : TriggerConditionRow
{
    internal override string Id => "caster";

    internal override bool Matches(ConditionDef condition) => condition is ConditionDef.SourceWasCastByYou;

    internal override bool AcceptsEvent(TriggerDef trigger) => trigger is TriggerDef.EntersSelf;

    // The draw witness plays the condition. Add other combinations when their joined instructions have games.
    internal override bool AcceptsInstruction(EffectDef effect) =>
        effect is EffectDef.Draw { Count: QuantityDef.Fixed { Value: 1 } };
}
