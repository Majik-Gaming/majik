using Majik.Core.CardText.Families;
using Majik.Core.Players;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Primitives;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>"Discard a card. If you do, draw ..." (CR 608.2c, 701.9a): the discard is an instruction, not a payment
    /// (<see cref="OptionalDiscardDraw"/>), and the draw happens only if a card was discarded, wherever that card went.</summary>
    public sealed record DiscardThenDraw : EffectDef
    {
        internal override TriggerOffer EventAmountNeeds => Then.EventAmountNeeds;

        public DiscardThenDraw(Draw then)
        {
            if (then is not { Count: QuantityDef.Fixed { Value: 1 or 2 } })
                throw new ArgumentException("The conditional draw must be one or two cards.", nameof(then));
            Then = then;
        }

        public Draw Then { get; }

        public override int CardsTakenFromLibrary(LibraryTakeProbe probe, Player player) =>
            Then.CardsTakenFromLibrary(probe, player);

        internal override BotIntent Intent => BotIntent.CardAdvantage;

        internal override string? SourceIn(DefinitionSourceWriter writer) =>
            Then.SourceIn(writer) is { } draw ? $"new EffectDef.DiscardThenDraw({draw})" : null;

        internal override async ValueTask Resolve(EffectContext context)
        {
            var discarded = await DiscardChoice.DiscardAsync(context.Resolution, context.Controller, 1).ConfigureAwait(false);
            if (discarded.Count > 0) await Then.Resolve(context).ConfigureAwait(false);
        }
    }
}
