using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Primitives;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>CR 118.2–5, 603.12. Pay any amount of one color, then trigger for that amount of damage to one target.</summary>
    public sealed record PayAnyColoredManaForReflexiveDamage(ManaColor Color) : EffectDef
    {
        internal override BotIntent Intent => BotIntent.Burn;

        internal override async ValueTask Resolve(EffectContext context)
        {
            if (context.SourceCard is not { } source) return;
            var resolution = context.Resolution;
            var controller = context.Controller;
            if (await ResolutionPayment.PayAnyAmountOfColorAsync(controller, source, Color, resolution,
                "deal that much damage to any target", Intent)
                .ConfigureAwait(false) is not { } amount) return;

            var trigger = new TriggeredAbilityDef(new TriggerDef.Reflexive(),
                new DealDamage(new Affected.Target(0), new QuantityDef.Fixed(amount)), Seq.Of(TargetSpec.AnyTarget()));
            await ReflexiveTrigger.FireAsync(trigger, source, controller, resolution).ConfigureAwait(false);
        }
    }
}
