using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Keywords;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>CR 701.57. The controller of the resolving spell or ability discovers the given amount.</summary>
    public sealed record Discover(QuantityDef Amount) : EffectDef
    {
        public QuantityDef Amount { get; } = CheckAmount(Amount);

        private static QuantityDef CheckAmount(QuantityDef amount)
        {
            ArgumentNullException.ThrowIfNull(amount);
            if (amount.Printed is < 0) throw new ArgumentOutOfRangeException(nameof(amount));
            return amount;
        }

        internal override BotIntent Intent => BotIntent.CardAdvantage;

        internal override string? SourceIn(DefinitionSourceWriter writer) =>
            Amount.SourceIn(writer) is { } amount ? $"new EffectDef.Discover({amount})" : null;

        internal override async ValueTask Resolve(EffectContext context) =>
            await DiscoverAction.RunAsync(context.Resolution, context.Controller, Amount.Evaluate(context))
                .ConfigureAwait(false);
    }
}
