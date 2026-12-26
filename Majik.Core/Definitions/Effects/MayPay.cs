using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Rules;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>"You may pay {cost}. If you do, [instruction]" (CR 118.12): the payment is offered as the ability
    /// resolves, and <see cref="Then"/> happens in the same resolution, with no priority between (CR 608.2c), when the
    /// player paid. A player who cannot pay is not asked (CR 118.3).</summary>
    public sealed record MayPay : EffectDef
    {
        public MayPay(CostDef.Mana price, EffectDef then)
        {
            ArgumentNullException.ThrowIfNull(price);
            ArgumentNullException.ThrowIfNull(then);
            _cost = ManaCost.Parse(price.Cost);
            if (_cost.HasX) throw new ArgumentException("The resolution payment must be fixed.", nameof(price));
            Price = price;
            Then = then;
        }

        private readonly ManaCost _cost;

        public CostDef.Mana Price { get; }

        public EffectDef Then { get; }

        internal override IEnumerable<LinkDef> Links => Then.Links;

        internal override BotIntent Intent => Then.Intent;

        internal override string? SelfWords => Then.SelfWords;

        internal override bool ReadsAnnouncedX => Then.ReadsAnnouncedX;

        internal override bool ReadsCastSpellPower => Then.ReadsCastSpellPower;

        internal override bool ContainsModalChoice => Then.ContainsModalChoice;

        public override bool DrawsAnnouncedX() => Then.DrawsAnnouncedX();

        // A pending offer forces no draw. At the decision count exactly what accepting it would take.
        public override int CardsTakenFromLibrary(LibraryTakeProbe probe, Player player) =>
            ReferenceEquals(probe.PayingFor, this) ? Then.CardsTakenFromLibrary(probe, player) : 0;

        public override RecipientChange? DescribeRecipientChange() => Then.DescribePaymentBenefit();

        public override bool TakesLife() => Then.TakesLife();

        public override int LifeChange(LibraryTakeProbe probe, Player player) => Then.LifeChange(probe, player);

        internal override string? SourceIn(DefinitionSourceWriter writer) =>
            Then.SourceIn(writer) is { } then
                ? $"new EffectDef.MayPay(new CostDef.Mana({DefinitionLiterals.Literal(Price.Cost)}), {then})"
                : null;

        internal override async ValueTask Resolve(EffectContext context)
        {
            var payer = context.Controller;
            var offer = PaymentOffer.MayPay(payer, _cost, context.SourceCard, Then.OptionalQuestion([]), IntentNow(context));
            // CR 118.12: whether "if you do" happens is whether the cost was paid, whatever the events then did.
            if (await ResolutionPayment.TryPayAsync(offer, context.Resolution).ConfigureAwait(false))
                await Then.Resolve(context).ConfigureAwait(false);
        }

        // What the bot is told the payment buys now: nothing when the instruction can no longer do anything, or would only
        // harm its own permanent or help another player's, or would draw from a library too short (CR 704.5b).
        private BotIntent IntentNow(EffectContext context)
        {
            var payer = context.Controller;
            // A payment is optional, so it forces no draw. At the offer judge the whole instruction,
            // including joined steps, before volunteering for a loss (CR 704.5a-b).
            if (context.SourceCard is { } source)
            {
                var probe = new LibraryTakeProbe(payer, source, context.X, context.Resolution.Game,
                    [.. context.Resolution.ChosenTargets.SelectMany(slot => slot).OfType<Player>()], DrawsOnly: true) { PayingFor = this };
                if (CardsTakenFromLibrary(probe, payer) > payer.Zones.Library.Count
                    || Then.TakesLife() && LifePayment.IsLethal(payer, -Then.LifeChange(probe, payer)))
                    return BotIntent.None;
            }
            if (DescribeRecipientChange() is { Who: Affected.Target or Affected.ThisObject or Affected.TriggeringPermanent } change)
            {
                // Zero picks can still resolve (CR 608.2b). A departed source is no longer affected (CR 400.7).
                var recipients = change.Who.Resolve(context);
                if (recipients.All(pick => pick is Permanent { Zone: ZoneType.Battlefield } permanent
                    && (ReferenceEquals(permanent.Controller, payer) != change.Helps
                        || !RequiredTargetsPolicy.Touches(change, permanent))))
                    return BotIntent.None;
            }

            // Every printed "if you do" is offered to buy something: an instruction with no intent of its own is card
            // advantage, which the bot pays for.
            return Then.Intent == BotIntent.None ? BotIntent.CardAdvantage : Then.Intent;
        }
    }
}
