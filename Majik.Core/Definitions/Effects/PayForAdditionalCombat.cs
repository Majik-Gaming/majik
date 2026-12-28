using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.CardText;
using Majik.Core.Effects;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;
using Majik.Core.Definitions.Metadata;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>CR 118.12, 608.2g, 701.26b, 500.8. Pay during resolution to untap the creatures
    /// attacking at that moment and insert a combat phase after this one.</summary>
    internal sealed record PayForAdditionalCombat : EffectDef
    {
        private static readonly Sequence PaidEffects = new(Seq.Of<EffectDef>(
            new Untap(new Affected.Each(Selector.Permanents(ObjectFilter.Is(CardType.Creature) & ObjectFilter.Attacking))),
            new AdditionalCombat()));

        [DefinitionDerived("The constructor parses Price.")]
        private readonly ManaCost _cost;

        public PayForAdditionalCombat(CostDef.Mana price)
        {
            ArgumentNullException.ThrowIfNull(price);
            _cost = ManaCost.Parse(price.Cost);
            if (_cost.HasX) throw new ArgumentException("The resolution payment must be fixed.", nameof(price));
            Price = price;
        }

        public CostDef.Mana Price { get; }

        internal override BotIntent Intent => BotIntent.Buff;

        internal override string SourceIn(DefinitionSourceWriter writer) =>
            $"new EffectDef.PayForAdditionalCombat(new CostDef.Mana({DefinitionLiterals.Literal(Price.Cost)}))";

        internal override async ValueTask Resolve(EffectContext context)
        {
            var offer = PaymentOffer.MayPay(context.Controller, _cost, context.SourceCard,
                "untap all attacking creatures and take an additional combat phase", Intent);
            if (await ResolutionPayment.TryPayAsync(offer, context.Resolution).ConfigureAwait(false))
                await PaidEffects.Resolve(context).ConfigureAwait(false);
        }
    }
}
