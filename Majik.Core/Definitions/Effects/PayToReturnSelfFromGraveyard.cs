using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.Core.Definitions.Metadata;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>"You may pay [mana]. If you do, return this card from your graveyard to your hand"
    /// (CR 109.5, 118.12, 400.7, 608.2c).</summary>
    public sealed record PayToReturnSelfFromGraveyard : EffectDef
    {
        public PayToReturnSelfFromGraveyard(CostDef.Mana price)
        {
            ArgumentNullException.ThrowIfNull(price);
            _cost = ManaCost.Parse(price.Cost);
            if (_cost.HasX) throw new ArgumentException("The resolution payment must be fixed.", nameof(price));
            Price = price;
        }

        public CostDef.Mana Price { get; }
        [DefinitionDerived("The constructor parses Price.")]
        private readonly ManaCost _cost;

        internal override BotIntent Intent => BotIntent.CardAdvantage;

        internal override string SourceIn(DefinitionSourceWriter writer) =>
            $"new EffectDef.PayToReturnSelfFromGraveyard(new CostDef.Mana({DefinitionLiterals.Literal(Price.Cost)}))";

        internal override async ValueTask Resolve(EffectContext context)
        {
            if (context.SourceCard is not { } source) return;

            var rc = context.Resolution;
            var player = context.Controller;
            var offer = PaymentOffer.MayPay(player, _cost, source, "return this card from your graveyard to your hand", Intent);
            // The decision precedes the return. A departed card does not undo the offer (CR 118.12, 608.2c).
            if (!await ResolutionPayment.TryPayAsync(offer, rc).ConfigureAwait(false)) return;

            // The entry trigger refers to the existing graveyard object, with no look-through to its next object (CR 400.7).
            if (source.Zone != ZoneType.Graveyard || source.Ref != rc.SourceObject || !ReferenceEquals(source.Owner, player)) return;
            if ((ResolvingGame.Zones(rc, null) ?? player.Game?.Services.Zones) is { } zones)
                await zones.MoveCardAsync(source, ZoneType.Graveyard, ZoneType.Hand, rc).ConfigureAwait(false);
        }
    }
}
