using Majik.Core.CardText;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Definitions.Metadata;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Primitives;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>CR 601.2d, 615.7: shields of a total divided as the spell or ability is put on the stack, one pool for each
    /// target's share, until the turn ends (CR 514.2). The share of a target that is illegal at resolution is lost
    /// (CR 608.2b).</summary>
    internal sealed record PreventDividedDamage : DividedAmongTargets
    {
        internal PreventDividedDamage(int targetSlot, QuantityDef.Fixed amount) : this(targetSlot, (QuantityDef)amount) { }

        [DefinitionConstructor]
        private PreventDividedDamage(int targetSlot, QuantityDef amount) : base(targetSlot, amount, prevents: true) { }

        internal override BotIntent Intent => BotIntent.Protection;

        internal override ValueTask Resolve(EffectContext context)
        {
            if (ResolvingGame.Replacements(context.Resolution) is not { } bus) return ValueTask.CompletedTask;
            var targets = context.Targets(TargetSlot);
            foreach (var share in context.Resolution.DamageDivisionOrEmpty)
                if (share.Amount > 0 && share.TargetSlotPosition < targets.Count
                    && targets[share.TargetSlotPosition] is { } target
                        and (Permanent { IsPresentOnBattlefield: true } or Player { IsInGame: true }))
                    bus.Register(new FiniteDamageShield(target, share.Amount, context.SourceCard, combatOnly: false));
            return ValueTask.CompletedTask;
        }

        internal override string? SourceIn(DefinitionSourceWriter writer) => Amount.SourceIn(writer) is { } amount
            ? $"new EffectDef.PreventDividedDamage({TargetSlot}, {amount})" : null;
    }
}
