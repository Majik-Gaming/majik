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
    public enum PaymentForm { IfPaid, Unless, Echo }

    /// <summary>A price offered during resolution, with the continuation selected by its receipt (CR 118.12,
    /// 118.12a). The ability's controller stays fixed even when a different player pays (CR 603.3a).</summary>
    public sealed record MayPay : EffectDef
    {
        public MayPay(CostDef price, EffectDef then) : this(price, then, null, null, PaymentForm.IfPaid) { }

        [DefinitionConstructor]
        public MayPay(CostDef price, EffectDef? then = null, EffectDef? otherwise = null,
            Affected? who = null, PaymentForm form = PaymentForm.IfPaid)
        {
            ArgumentNullException.ThrowIfNull(price);
            if (then is null && otherwise is null) throw new ArgumentNullException(nameof(then));
            var (supported, mana) = price.ResolutionPrice();
            if (!supported) throw new ArgumentException("This cost is not supported for a resolution payment.", nameof(price));
            if (mana?.HasX == true) throw new ArgumentException("The mana payment must be fixed.", nameof(price));
            _mana = mana;
            Price = price;
            _paid = then;
            Otherwise = otherwise;
            Who = who;
            Form = form;
        }

        [DefinitionDerived("The constructor parses the resolution price.")]
        private readonly ManaCost? _mana;

        public CostDef Price { get; }

        [DefinitionDerived("Stored as the printed then arm by DefinitionMember.")]
        private readonly EffectDef? _paid;

        [DefinitionMember("Then")]
        public EffectDef? Paid => _paid;

        public EffectDef? Otherwise { get; }
        public Affected? Who { get; }
        public PaymentForm Form { get; }
        public EffectDef Then => Paid ?? Otherwise!;

        internal override string? TriggerKeyword => Form == PaymentForm.Echo ? "Echo" : null;

        internal bool ChoosesX => Price is CostDef.TapPermanents { ChoosesX: true };

        internal override IEnumerable<LinkDef> Links => Who is null && Otherwise is null
            ? Then.Links : (Who?.Links ?? []).Concat(Paid?.Links ?? []).Concat(Otherwise?.Links ?? []);

        internal override BotIntent Intent => Paid?.Intent ?? BotIntent.None;

        internal override string? SelfWords => Paid?.SelfWords ?? Otherwise?.SelfWords;

        internal override bool ReadsAnnouncedX =>
            (!ChoosesX && Paid?.ReadsAnnouncedX == true) || Otherwise?.ReadsAnnouncedX == true;

        internal override bool ReadsCastSpellPower => Paid?.ReadsCastSpellPower == true || Otherwise?.ReadsCastSpellPower == true;

        internal override bool CopiesTriggeringCast => Paid?.CopiesTriggeringCast == true || Otherwise?.CopiesTriggeringCast == true;

        internal override TriggerOffer EventAmountNeeds => (Paid?.EventAmountNeeds ?? TriggerOffer.None)
            | (Otherwise?.EventAmountNeeds ?? TriggerOffer.None);

        internal override bool ContainsModalChoice => Paid?.ContainsModalChoice == true || Otherwise?.ContainsModalChoice == true;

        public override bool DrawsAnnouncedX() =>
            (!ChoosesX && Paid?.DrawsAnnouncedX() == true) || Otherwise?.DrawsAnnouncedX() == true;

        // A pending offer forces no draw. At the decision count exactly what accepting it would take.
        public override int CardsTakenFromLibrary(LibraryTakeProbe probe, Player player) =>
            ReferenceEquals(probe.PayingFor, this) ? Paid?.CardsTakenFromLibrary(probe, player) ?? 0 : 0;

        public override RecipientChange? DescribeRecipientChange() => Paid?.DescribePaymentBenefit();

        internal override bool HelpsEachWithCounters(int slot) => Paid?.HelpsEachWithCounters(slot) == true;

        public override bool TakesLife() => Paid?.TakesLife() == true;

        public override int LifeChange(LibraryTakeProbe probe, Player player) => Paid?.LifeChange(probe, player) ?? 0;

        internal override string? SourceIn(DefinitionSourceWriter writer) =>
            Write(writer, Paid?.SourceIn(writer), Otherwise?.SourceIn(writer));

        internal override string? SourceInCastTrigger(DefinitionSourceWriter writer) =>
            Write(writer, InCast(Paid, writer), InCast(Otherwise, writer));

        private static string? InCast(EffectDef? arm, DefinitionSourceWriter writer) => arm?.CopiesTriggeringCast == true
            ? arm.SourceInCastTrigger(writer) : arm?.SourceIn(writer);

        private string? Write(DefinitionSourceWriter writer, string? then, string? otherwise)
        {
            if (ActivationCostSource.Write(Price, writer.CardName, writer.Namespaces) is not { } price
                || Paid is not null && then is null || Otherwise is not null && otherwise is null) return null;
            if (Form == PaymentForm.IfPaid && Otherwise is null && Who is null)
                return $"new EffectDef.MayPay({price}, {then})";
            var who = Who?.SourceIn(writer);
            return Who is not null && who is null ? null
                : $"new EffectDef.MayPay({price}, {then ?? "null"}, {otherwise ?? "null"}, {who ?? "null"}, EffectDef.PaymentForm.{Form})";
        }

        internal override async ValueTask Resolve(EffectContext context)
        {
            // CR 109.5, 603.3a: the resolving ability keeps its controller when the source changes hands.
            var payer = context.Controller;
            if (Who is not null)
            {
                if (Who.Resolve(context) is not [Player chosen]) return;
                payer = chosen;
            }
            if (payer.HasLost) return;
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

            var probe = Paid is null || source is null ? null : new LibraryTakeProbe(payer, source, context.X, context.Resolution.Game,
                [.. context.Resolution.ChosenTargets.SelectMany(slot => slot).OfType<Player>()], DrawsOnly: true)
            {
                PayingFor = this,
                TriggeringAmount = context.Resolution.TriggeringAmount,
                TriggeringCastManaSpent = context.Resolution.TriggeringCastManaSpent,
                TriggeringPlayer = context.Resolution.TriggeringPlayer,
            };
            var mana = _mana ?? ManaCost.Zero;
            var offer = Otherwise is SacrificeSource && source is not null
                ? PaymentOffer.SacrificeUnless(payer, mana, source, otherCosts: other) with
                {
                    AtStake = context.Resolution.SourceIsStillThatPermanent(source)
                        && ReferenceEquals(source.Controller, context.Controller) ? source : null,
                }
                : PaymentOffer.MayPay(payer, mana, source, Paid?.OptionalQuestion([]),
                    Paid is null ? BotIntent.None : IntentNow(context, probe), other)
                with
                {
                    ConditionalEffect = probe is null ? null : (this, probe),
                    SacrificeBenefit = Price is CostDef.Sacrifice ? context : null,
                };
            // CR 118.12: the receipt records whether the player paid, whatever the resulting events did.
            if (await ResolutionPayment.PayWithReceiptAsync(offer, context.Resolution).ConfigureAwait(false) is not { Paid: true } paid)
            {
                if (!context.Controller.HasLost && Otherwise is not null)
                    await Otherwise.Resolve(context).ConfigureAwait(false);
                return;
            }
            if (Paid is null) return;
            // CR 107.3f, 608.2h: one X for every instruction, fixed by the completed payment.
            var bound = ChoosesX
                ? context.WithX(paid.PaidObjects.Where(part => part.Action == ObjectCostAction.Tap).Sum(part => part.Objects.Length))
                : context;
            if (Price is CostDef.Sacrifice)
                bound = bound.WithPaidObjects(paid.PaidObjects);
            await Paid.Resolve(bound).ConfigureAwait(false);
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
