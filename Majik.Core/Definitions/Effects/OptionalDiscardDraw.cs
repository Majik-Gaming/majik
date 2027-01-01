using Majik.Core.CardText.Families;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.ValueObjects;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>"You may discard a card. If you do, draw ..." (CR 118.12, 603.5,
    /// 608.2c, 701.9). The discard is a cost chosen during resolution.</summary>
    public sealed record OptionalDiscardDraw : EffectDef
    {
        internal override Players.Agents.BotPolicies.AimPrice PriceOfAim(object aimed, bool itself, bool optional, int side) =>
            new(false, 0, side, 0);

        internal override TriggerOffer EventAmountNeeds => Then.EventAmountNeeds;

        public OptionalDiscardDraw(Draw then)
        {
            if (then is not { Count: QuantityDef.Fixed { Value: 1 or 2 } })
                throw new ArgumentException("The conditional draw must be one or two cards.", nameof(then));
            Then = then;
        }

        public Draw Then { get; }

        internal override BotIntent Intent => BotIntent.CardAdvantage;

        // CR 118.12: with no other card in hand there is nothing to discard, so nothing is drawn.
        internal override Func<Game.SpellEmptinessProbe, bool> WouldChangeSpell => static probe =>
            probe.Caster.Zones.Hand.CardsView.Any(card => !ReferenceEquals(card, probe.Spell));

        internal override string? SourceIn(DefinitionSourceWriter writer) =>
            Then.SourceIn(writer) is { } draw ? $"new EffectDef.OptionalDiscardDraw({draw})" : null;

        internal override async ValueTask Resolve(EffectContext context)
        {
            if (context.SourceCard is not { } source) return;
            var payer = context.Controller;
            var cost = new CostDef.Discard(1).Bind(new CostContext(source, payer));
            var draws = Then.Count is QuantityDef.Fixed { Value: var printed } ? printed : 0;
            var benefit = draws == 1 ? "draw a card" : "draw two cards";
            var offer = PaymentOffer.MayPay(payer, ManaCost.Zero, source, benefit, Intent, [cost]) with { CardsDrawn = draws };
            if (await ResolutionPayment.TryPayAsync(offer, context.Resolution).ConfigureAwait(false))
                await Then.Resolve(context).ConfigureAwait(false);
        }
    }
}
