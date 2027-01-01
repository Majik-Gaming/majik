using Majik.Core.CardText;
using Majik.Core.Effects;
using Majik.Core.Primitives;
using Majik.Core.Targeting;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>Sets base power and toughness in layer 7b until cleanup (CR 611.2c, 613.4b, 514.2).</summary>
    public sealed record SetBasePt(Affected.Target Who, int Power, int Toughness) : EffectDef
    {
        internal override int? JoinedTargetSlot => Who.Slot;
        internal override EffectDef? AtJoinedTarget(int slot) => this with { Who = Who with { Slot = slot } };

        internal override ValueTask Resolve(EffectContext context)
        {
            using var change = Fx.ChangeTogether(context.Controller);
            foreach (var affected in Who.Resolve(context))
                if (Affecting.Permanent(affected, Who) is { ActiveEffects: { } effects } creature)
                    effects.Register(PtEffects.AnimatedBasePt(creature, Power, Toughness), context.Resolution);
            return ValueTask.CompletedTask;
        }

        internal override string? SourceIn(DefinitionSourceWriter writer) =>
            Who.SourceIn(writer) is { } who
                ? $"new EffectDef.SetBasePt({who}, {DefinitionLiterals.Number(Power)}, {DefinitionLiterals.Number(Toughness)})"
                : null;
    }
}
