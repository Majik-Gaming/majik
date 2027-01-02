using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Costs;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Rules;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.Core.Definitions.Metadata;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    public enum PaymentForm { IfPaid, Unless, Echo }

    /// <summary>An instruction that can follow a refusal ("[this] unless [player] pays [cost]", CR 118.12a). It words the
    /// question and says what is at stake, so neither a person nor a bot takes the consequence for something to buy. A new one
    /// gives its offer here and its value in <see cref="PaymentOfferPolicy"/>. <see cref="MayPay"/> stays as it is.</summary>
    internal interface IUnpaidArm
    {
        bool DescribesUnpaidCost => true;

        PaymentOffer? OfferToAvoid(Player payer, ManaCost mana, IReadOnlyList<ICost>? other, EffectContext context);
    }

    /// <summary>A price offered during resolution, with the continuation selected by its receipt (CR 118.12,
    /// 118.12a). The ability's controller stays fixed even when a different player pays (CR 603.3a).</summary>
    public sealed record MayPay : EffectDef
    {
        internal override IEnumerable<EffectDef> InnerEffects => Present(Then, Otherwise);

        public MayPay(CostDef price, EffectDef then) : this(price, then, null, null, PaymentForm.IfPaid) { }

        [DefinitionConstructor]
        public MayPay(CostDef price, EffectDef? then = null, EffectDef? otherwise = null,
            Affected? who = null, PaymentForm form = PaymentForm.IfPaid)
        {
            ArgumentNullException.ThrowIfNull(price);
            if (then is null && otherwise is null) throw new ArgumentNullException(nameof(then));
            if (otherwise is not (null or IUnpaidArm { DescribesUnpaidCost: true }))
                throw new ArgumentException($"{otherwise.GetType().Name} does not say what a player who refuses to pay loses.", nameof(otherwise));
            var (supported, mana) = price.ResolutionPrice();
            if (!supported) throw new ArgumentException("This cost is not supported for a resolution payment.", nameof(price));
            if (mana?.HasX == true) throw new ArgumentException("The mana payment must be fixed.", nameof(price));
            _mana = mana;
            Price = price;
            Then = then;
            Otherwise = otherwise;
            Who = who;
            Form = form;
        }

        [DefinitionDerived("The constructor parses the resolution price.")]
        private readonly ManaCost? _mana;

        public CostDef Price { get; }

        /// <summary>What happens when the player paid. Null for "[instruction] unless [player] pays".</summary>
        public EffectDef? Then { get; }

        /// <summary>What happens when nobody paid (CR 118.12a). Only an <see cref="IUnpaidArm"/>. No forecast of a benefit
        /// reads it: ask <see cref="Then"/> for what a payment buys.</summary>
        public EffectDef? Otherwise { get; }

        public Affected? Who { get; }
        public PaymentForm Form { get; }

        internal override string? TriggerKeyword => Form == PaymentForm.Echo ? "Echo" : null;

        internal bool ChoosesX => Price is CostDef.TapPermanents { ChoosesX: true };

        internal override IEnumerable<LinkDef> Links => Who is null && Otherwise is null
            ? Then!.Links : (Who?.Links ?? []).Concat(Then?.Links ?? []).Concat(Otherwise?.Links ?? []);

        internal override BotIntent Intent => Then?.Intent ?? (Otherwise is CounterSpell ? BotIntent.Counter : BotIntent.None);

        internal override double ModeWorth(ModeJudge.View view) =>
            Form == PaymentForm.Unless && Then is null && Otherwise is CounterSpell counter
                ? counter.ModeWorth(view)
                : base.ModeWorth(view);

        internal override string? SelfWords => Then?.SelfWords ?? Otherwise?.SelfWords
            ?? (Price as CostDef.SacrificeSelf)?.PrintedReference;

        internal override bool ReadsAnnouncedX =>
            Price is CostDef.CountedMana { Amount.NeedsCastValues: true }
            || (!ChoosesX && Then?.ReadsAnnouncedX == true) || Otherwise?.ReadsAnnouncedX == true;

        internal override bool ReadsCastSpellPower => Then?.ReadsCastSpellPower == true || Otherwise?.ReadsCastSpellPower == true;

        internal override bool NamesTriggeringCast => Then?.NamesTriggeringCast == true || Otherwise?.NamesTriggeringCast == true;

        internal override TriggerOffer EventAmountNeeds => (Then?.EventAmountNeeds ?? TriggerOffer.None)
            | (Otherwise?.EventAmountNeeds ?? TriggerOffer.None)
            | ((Price as CostDef.CountedMana)?.Amount.EventAmountOffer ?? TriggerOffer.None);

        public override bool DrawsAnnouncedX() =>
            (!ChoosesX && Then?.DrawsAnnouncedX() == true) || Otherwise?.DrawsAnnouncedX() == true;

        // A pending offer forces no draw. At the decision count exactly what accepting it would take.
        public override int CardsTakenFromLibrary(LibraryTakeProbe probe, Player player) =>
            ReferenceEquals(probe.PayingFor, this) ? Then?.CardsTakenFromLibrary(probe, player) ?? 0 : 0;

        public override RecipientChange? DescribeRecipientChange() => Then?.DescribePaymentBenefit();

        internal override bool HelpsEachWithCounters(int slot) => Then?.HelpsEachWithCounters(slot) == true;

        public override bool TakesLife() => Then?.TakesLife() == true;

        public override int LifeChange(LibraryTakeProbe probe, Player player) => Then?.LifeChange(probe, player) ?? 0;

        internal override string? SourceIn(DefinitionSourceWriter writer) =>
            Write(writer, Then?.SourceIn(writer), Otherwise?.SourceIn(writer));

        internal override string? SourceInCastTrigger(DefinitionSourceWriter writer) =>
            Write(writer, InCast(Then, writer), InCast(Otherwise, writer));

        private static string? InCast(EffectDef? arm, DefinitionSourceWriter writer) => arm?.NamesTriggeringCast == true
            ? arm.SourceInCastTrigger(writer) : arm?.SourceIn(writer);

        private string? Write(DefinitionSourceWriter writer, string? then, string? otherwise)
        {
            var price = Price is CostDef.CountedMana counted ? counted.SourceIn(writer)
                : ActivationCostSource.Write(Price, writer.CardName, writer.Namespaces);
            if (price is null
                || Then is not null && then is null || Otherwise is not null && otherwise is null) return null;
            if (Form == PaymentForm.IfPaid && Otherwise is null && Who is null)
                return $"new EffectDef.MayPay({price}, {then})";
            var who = Who?.SourceIn(writer);
            return Who is not null && who is null ? null
                : $"new EffectDef.MayPay({price}, {then ?? "null"}, {otherwise ?? "null"}, {who ?? "null"}, EffectDef.PaymentForm.{Form})";
        }

        internal override ValueTask Resolve(EffectContext context) => Resolve(context, []);

        internal async ValueTask Resolve(EffectContext context, IReadOnlyList<TargetSpec> targets)
        {
            // CR 109.5, 603.3a: the resolving ability keeps its controller when the source changes hands.
            var payer = context.Controller;
            if (Who is not null)
            {
                var asked = Who.Resolve(context);
                if (asked.Count > 1) throw new NotSupportedException("A payment asks one player. Several need an order (CR 101.4).");
                // CR 118.12a: a player who is gone pays nothing.
                if (asked is not [Player { HasLost: false } chosen])
                {
                    await Unpaid(context).ConfigureAwait(false);
                    return;
                }
                payer = chosen;
            }
            if (payer.HasLost) return;
            var source = context.SourceCard;
            var mana = _mana ?? (Price as CostDef.CountedMana)?.AtResolution(context);
            IReadOnlyList<ICost>? other = null;
            if (mana is null)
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

            var probe = Then is null || source is null ? null : new LibraryTakeProbe(payer, source, context.X, context.Resolution.Game,
                [.. context.Resolution.ChosenTargets.SelectMany(slot => slot).OfType<Player>()], DrawsOnly: true)
            {
                PayingFor = this,
                TriggeringAmount = context.Resolution.TriggeringAmount,
                TriggeringCastManaSpent = context.Resolution.TriggeringCastManaSpent,
                TriggeringPlayer = context.Resolution.TriggeringPlayer,
            };
            var offer = Otherwise is IUnpaidArm consequence
                ? consequence.OfferToAvoid(payer, mana ?? ManaCost.Zero, other, context)
                : PaymentOffer.MayPay(payer, mana ?? ManaCost.Zero, source,
                    Then is AttachSource attach && attach.Move(context) is { } move ? AttachSource.Words(move)
                        : Then is { } benefit && benefit.DescribeBorrowedTarget() is int slot && slot >= 0 && slot < targets.Count
                            ? MayPayRow.BenefitWords(benefit, targets)
                            : Then is CreateCreatureTokens { Attachment: null } && context.Resolution.ChosenTargets.Count == 0
                                ? null : Then!.OptionalQuestion([]),
                    IntentNow(context, payer, probe, mana?.CheapestTotal ?? 0), other,
                    instruction: context.Resolution.ChosenTargets.Count == 0 ? MayPayRow.BenefitWords(Then!) : null)
                with
                {
                    ConditionalEffect = probe is null ? null : (this, probe),
                    SacrificeBenefit = ResolutionCostWords.IsSacrifice(Price) ? context : null,
                };
            // CR 118.12: the receipt records whether the player paid, whatever the resulting events did.
            // CR 118.5: even a price that evaluates to {0} must be acknowledged.
            if (offer is null) return;
            if (await ResolutionPayment.PayWithReceiptAsync(offer, context.Resolution).ConfigureAwait(false) is not { Paid: true } paid)
            {
                await Unpaid(context).ConfigureAwait(false);
                return;
            }
            if (Then is null) return;
            // CR 107.3f, 608.2h: one X for every instruction, fixed by the completed payment.
            var bound = ChoosesX
                ? context.WithX(paid.PaidObjects.Where(part => part.Action == ObjectCostAction.Tap).Sum(part => part.Objects.Length))
                : context;
            if (ResolutionCostWords.IsSacrifice(Price))
                bound = bound.WithPaidObjects(paid.PaidObjects);
            await Then.Resolve(bound).ConfigureAwait(false);
        }

        private ValueTask Unpaid(EffectContext context) =>
            Otherwise is null || context.Controller.HasLost ? ValueTask.CompletedTask : Otherwise.Resolve(context);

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
        private BotIntent IntentNow(EffectContext context, Player payer, LibraryTakeProbe? probe, int manaPrice)
        {
            var then = Then!;
            // A payment is optional, so it forces no draw. At the offer judge the whole instruction,
            // including joined steps, before volunteering for a loss (CR 704.5a-b).
            if (probe is not null && ((EmptiesLibrary(probe, payer)
                    && payer.Replacements?.SavesFromEmptyLibrary(payer) != true)
                || then.TakesLife() && LifePayment.IsLethal(payer, -then.LifeChange(probe, payer))))
                return BotIntent.None;
            if (BorrowedCreaturePolicy.ControlOf(then) is { } control)
                return BorrowedCreaturePolicy.ResolutionGain(then, control, context) > 2 * manaPrice
                    ? BotIntent.Removal : BotIntent.NoBenefit;
            if (Players.Agents.LifeLossRule.OnlyGainsInVain(then, payer, context)) return BotIntent.None;
            if (then is CreateCreatureTokens { Attachment: not null } tokens
                && !AttachmentWorth.PaysForCreatedBearer(tokens, context, payer, manaPrice))
                return BotIntent.None;
            if (Players.Agents.AttachmentWorth.AtResolution(then, context, payer) is <= 2) return BotIntent.BenefitsOpponent;
            if (Players.Agents.TokenCopyPolicy.ResolutionWorth(then, context) is <= 0
                || Players.Agents.BriefTokenPolicy.ResolutionWorth(then, context) is <= 0)
                return BotIntent.None;
            // CR 400.7e: the card that died has left the graveyard since, or comes back for another player.
            if (then is ReturnFromGraveyard { Who: Affected.DepartedSource } back
                && (context.DepartedSourceInGraveyard() is not { } died
                    || back.To is ReturnTo.Hand or ReturnTo.Battlefield { UnderOwnersControl: true } && died.Owner != payer))
                return BotIntent.None;
            // Damage to a group also hits the payer's own side, so the board decides what it buys.
            if (Players.Agents.GroupDamageWorth.ShapeOf(then) is { } sweep && context.SourceCard is { } dealer
                && context.Resolution.Game?.AsSeenBy(payer) is { } view)
                return Players.Agents.GroupDamageWorth.ForResolution(sweep, view, dealer) > 0 ? BotIntent.Removal : BotIntent.None;
            if (DescribeRecipientChange() is { Who: Affected.Target or Affected.ThisObject or Affected.TriggeringPermanent } change)
            {
                // Zero picks can still resolve (CR 608.2b). A departed source is no longer affected (CR 400.7).
                var recipients = change.Who.Resolve(context);
                if (recipients.All(pick => pick is Permanent { IsPresentOnBattlefield: true } permanent
                    && (ReferenceEquals(permanent.Controller, payer) != change.Helps
                        || !RequiredTargetsPolicy.Touches(change, permanent))))
                    return BotIntent.None;
            }

            // The player who would discard was chosen before the offer (CR 603.3d), and may have no card left.
            if (then is PlayersDiscard { UnlessKind: null, Who: Drawers.Target } discard)
                return discard.Who.Resolve(context).Any(player =>
                        Players.Agents.BotPolicies.DiscardWorth.For(payer, player, discard.EstimatedCount) > 0)
                    ? BotIntent.CardAdvantage : BotIntent.None;

            // Every printed "if you do" is offered to buy something: an instruction with no intent of its own is card
            // advantage, which the bot pays for.
            return then.Intent == BotIntent.None ? BotIntent.CardAdvantage : then.Intent;
        }
    }
}
