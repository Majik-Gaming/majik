using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Costs;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Rules;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.Core.Definitions.Metadata;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>"You may [cost]. If you do, [instruction]" (CR 118.12): the payment is offered as the ability
    /// resolves, and <see cref="Then"/> happens in the same resolution, with no priority between (CR 608.2c), when the
    /// player paid. A player who cannot pay is not asked (CR 118.3).</summary>
    public sealed record MayPay : EffectDef
    {
        public MayPay(CostDef price, EffectDef then)
        {
            ArgumentNullException.ThrowIfNull(price);
            ArgumentNullException.ThrowIfNull(then);
            var (supported, mana) = price.ResolutionPrice();
            if (!supported) throw new ArgumentException("This cost is not supported for a resolution payment.", nameof(price));
            if (mana?.HasX == true) throw new ArgumentException("The mana payment must be fixed.", nameof(price));
            _mana = mana;
            Price = price;
            Then = then;
        }

        [DefinitionDerived("The constructor parses the resolution price.")]
        private readonly ManaCost? _mana;

        public CostDef Price { get; }

        public EffectDef Then { get; }

        internal bool ChoosesX => Price is CostDef.TapPermanents { ChoosesX: true };

        internal override IEnumerable<LinkDef> Links => Then.Links;

        internal override BotIntent Intent => Then.Intent;

        internal override string? SelfWords => Then.SelfWords;

        internal override bool ReadsAnnouncedX => !ChoosesX && Then.ReadsAnnouncedX;

        internal override bool ReadsCastSpellPower => Then.ReadsCastSpellPower;

        internal override bool CopiesTriggeringCast => Then.CopiesTriggeringCast;

        internal override TriggerOffer EventAmountNeeds => Then.EventAmountNeeds;

        internal override bool ContainsModalChoice => Then.ContainsModalChoice;

        public override bool DrawsAnnouncedX() => !ChoosesX && Then.DrawsAnnouncedX();

        // A pending offer forces no draw. At the decision count exactly what accepting it would take.
        public override int CardsTakenFromLibrary(LibraryTakeProbe probe, Player player) =>
            ReferenceEquals(probe.PayingFor, this) ? Then.CardsTakenFromLibrary(probe, player) : 0;

        public override RecipientChange? DescribeRecipientChange() => Then.DescribePaymentBenefit();

        internal override bool HelpsEachWithCounters(int slot) => Then.HelpsEachWithCounters(slot);

        public override bool TakesLife() => Then.TakesLife();

        public override int LifeChange(LibraryTakeProbe probe, Player player) => Then.LifeChange(probe, player);

        internal override string? SourceIn(DefinitionSourceWriter writer) => Write(writer, Then.SourceIn(writer));

        internal override string? SourceInCastTrigger(DefinitionSourceWriter writer) =>
            Write(writer, Then.SourceInCastTrigger(writer));

        private string? Write(DefinitionSourceWriter writer, string? then) =>
            then is not null && ActivationCostSource.Write(Price, writer.CardName, writer.Namespaces) is { } price
                ? $"new EffectDef.MayPay({price}, {then})"
                : null;

        internal override async ValueTask Resolve(EffectContext context)
        {
            // CR 109.5, 603.3a: the resolving ability keeps its controller when the source changes hands.
            var payer = context.Controller;
            var source = context.SourceCard;
            IReadOnlyList<ICost>? other = null;
            if (_mana is null)
            {
                if (source is null) return;
                var cost = new CostContext(source, payer)
                {
                    Resolving = true,
                    SourceHasLeft = context.SourceHasLeft,
                };
                other = [Price is CostDef.TapPermanents { ChoosesX: true } tap
                    ? tap.BindTap(cost, TapForX(context)) : Price.Bind(cost)];
            }

            var probe = source is null ? null : new LibraryTakeProbe(payer, source, context.X, context.Resolution.Game,
                [.. context.Resolution.ChosenTargets.SelectMany(slot => slot).OfType<Player>()], DrawsOnly: true)
            {
                PayingFor = this,
                TriggeringAmount = context.Resolution.TriggeringAmount,
                TriggeringCastManaSpent = context.Resolution.TriggeringCastManaSpent,
                TriggeringPlayer = context.Resolution.TriggeringPlayer,
            };
            var offer = PaymentOffer.MayPay(payer, _mana ?? ManaCost.Zero, source, Then.OptionalQuestion([]), IntentNow(context, probe), other)
                with
                {
                    ConditionalEffect = probe is null ? null : (this, probe),
                    SacrificeBenefit = Price is CostDef.Sacrifice ? context : null,
                };
            // CR 118.12: the receipt records whether the player paid, whatever the resulting events did.
            if (await ResolutionPayment.PayWithReceiptAsync(offer, context.Resolution).ConfigureAwait(false) is not { Paid: true } paid)
                return;
            // CR 107.3f, 608.2h: one X for every instruction, fixed by the completed payment.
            var bound = ChoosesX
                ? context.WithX(paid.PaidObjects.Where(part => part.Action == ObjectCostAction.Tap).Sum(part => part.Objects.Length))
                : context;
            if (Price is CostDef.Sacrifice)
                bound = bound.WithPaidObjects(paid.PaidObjects);
            await Then.Resolve(bound).ConfigureAwait(false);
        }

        private TapRequirement TapForX(EffectContext context)
        {
            var damage = (Then as Sequence)?.Steps.OfType<DealDamage>()
                .FirstOrDefault(step => step.Amount == QuantityDef.AnnouncedX);
            if (damage?.Recipient is not Affected.AttackedByIt attacked) return TapRequirement.AnyNumber;
            var recipient = attacked.Resolve(context).SingleOrDefault();
            return TapRequirement.AnyNumber with
            {
                WinningCount = recipient is Player { LifeTotal: > 0 } opponent && opponent != context.Controller
                    ? opponent.LifeTotal : null,
                NoBenefit = recipient is null && (context.SourceHasLeft || context.Source is not { } permanent
                    || Combat.CombatStatus.Of(context.Controller)?.IsAttacking(permanent) != true),
            };
        }

        // What the bot is told the payment buys now: nothing when the instruction can no longer do anything, or would only
        // harm its own permanent or help another player's, or would draw from a library too short (CR 704.5b).
        private BotIntent IntentNow(EffectContext context, LibraryTakeProbe? probe)
        {
            var payer = context.Controller;
            // A payment is optional, so it forces no draw. At the offer judge the whole instruction,
            // including joined steps, before volunteering for a loss (CR 704.5a-b).
            if (probe is not null && ((CardsTakenFromLibrary(probe, payer) > payer.Zones.Library.Count
                    && payer.Replacements?.SavesFromEmptyLibrary(payer) != true)
                || Then.TakesLife() && LifePayment.IsLethal(payer, -Then.LifeChange(probe, payer))))
                return BotIntent.None;
            if (Players.Agents.LifeLossRule.OnlyGainsInVain(Then, payer)) return BotIntent.None;
            if (Players.Agents.TokenCopyPolicy.ResolutionWorth(Then, context) is <= 0
                || Players.Agents.BriefTokenPolicy.ResolutionWorth(Then, context) is <= 0)
                return BotIntent.None;
            if (DescribeRecipientChange() is { Who: Affected.Target or Affected.ThisObject or Affected.TriggeringPermanent } change)
            {
                // Zero picks can still resolve (CR 608.2b). A departed source is no longer affected (CR 400.7).
                var recipients = change.Who.Resolve(context);
                if (recipients.All(pick => pick is Permanent { IsPresentOnBattlefield: true } permanent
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
