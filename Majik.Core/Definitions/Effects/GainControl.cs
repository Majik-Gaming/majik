using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.Effects;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>Gain control of one still-legal target with no stated duration (CR 608.2b, 611.2a, 613.1b).</summary>
    public sealed record GainControl(int TargetSlot) : EffectDef
    {
        internal override BotIntent Intent => BotIntent.Removal;

        internal override string SourceIn(DefinitionSourceWriter writer) =>
            $"new EffectDef.GainControl({DefinitionLiterals.Number(TargetSlot)})";

        internal override ValueTask Resolve(EffectContext context)
        {
            if (context.Target(TargetSlot) is Permanent { Zone: ZoneType.Battlefield, ActiveEffects: { } effects } permanent)
                effects.Register(ControlEffects.Gain(permanent, context.Controller), context.Resolution);
            return ValueTask.CompletedTask;
        }
    }
}
