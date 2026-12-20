using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>Gain control of one still-legal target for the stated duration (CR 608.2b, 611.2a-b, 613.1b).</summary>
    public sealed record GainControl(int TargetSlot) : EffectDef
    {
        public DurationDef.Conditional? Duration { get; init; }

        internal override BotIntent Intent => BotIntent.Removal;
        internal override string? SelfWords => Duration?.SourceWords;

        internal override string? SourceIn(DefinitionSourceWriter writer)
        {
            var effect = $"new EffectDef.GainControl({DefinitionLiterals.Number(TargetSlot)})";
            if (Duration is null) return effect;
            return writer.Duration(Duration) is { } duration ? $"{effect} {{ Duration = {duration} }}" : null;
        }

        internal override ValueTask Resolve(EffectContext context)
        {
            if (context.Target(TargetSlot) is not Permanent { Zone: ZoneType.Battlefield, ActiveEffects: { } effects } permanent)
                return ValueTask.CompletedTask;

            if (Duration is null)
                effects.Register(ControlEffects.Gain(permanent, context.Controller), context.Resolution);
            else if (context.CurrentSource is { Zone: ZoneType.Battlefield } source)
                effects.Register(ControlEffects.GainWhile(permanent, context.Controller, source, Duration), context.Resolution);
            return ValueTask.CompletedTask;
        }
    }
}
