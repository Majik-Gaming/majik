using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Primitives;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>CR 109.5, 119.3 and 603.3a. The ability's controller gains the evaluated amount.</summary>
    public sealed record GainLife(QuantityDef Amount) : EffectDef
    {
        internal override BotIntent Intent => BotIntent.Heal;

        internal override QuantityDef? PlayerAmount => Amount;

        // CR 119.10: a counted gain of nothing is no gain.
        internal override Func<Game.SpellEmptinessProbe, bool>? WouldChangeSpell =>
            Amount.AsCounted is null ? null : Amount.AboveZero;

        internal override string? SourceIn(DefinitionSourceWriter writer) =>
            Amount.SourceIn(writer) is { } amount ? $"new EffectDef.GainLife({amount})" : null;

        internal override ValueTask Resolve(EffectContext context)
        {
            var amount = Amount.Evaluate(context);
            if (amount > 0) Fx.GainLife(context.Controller, amount);
            return ValueTask.CompletedTask;
        }
    }
}
