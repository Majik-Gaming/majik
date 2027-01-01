using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.ValueObjects;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>The ability's controller sacrifices its source, while it is still that object and under
    /// their control (CR 400.7, 701.21a).</summary>
    public sealed record SacrificeSource(Affected.ThisObject Object) : EffectDef, IUnpaidArm
    {
        public bool AtEndOfCombat { get; init; }

        private static readonly TokenFate CombatFate =
            new(TokenFateAction.Sacrifice, TokenFateTiming.EndOfCombat, TokenFateReference.It);

        internal override string? SelfWords => Object.PrintedReference;
        internal override BotIntent Intent => BotIntent.BenefitsOpponent;
        internal override int CoinFlipPositionValue(Game.GameContext game, ICard source) =>
            source is Permanent own ? -SacrificeTradePolicy.CostOfGivingUp(own) : 0;

        internal override string? OptionalQuestion(IReadOnlyList<Targeting.TargetSpec> targets) =>
            "sacrifice " + Object.PrintedReference + (AtEndOfCombat ? TokenFate.EndOfCombat : "");

        internal override string? SourceIn(DefinitionSourceWriter writer) =>
            $"new EffectDef.SacrificeSource({Object.SourceIn(writer)})"
                + (AtEndOfCombat ? " { AtEndOfCombat = true }" : "");

        internal override string? SourceInCastTrigger(DefinitionSourceWriter writer) => SourceIn(writer);

        // A source that left, or that another player took, may still be paid for. Then nothing is at stake (CR 400.7, 701.21a).
        PaymentOffer IUnpaidArm.OfferToAvoid(Player payer, ManaCost mana, IReadOnlyList<ICost>? other, EffectContext context)
        {
            var source = context.SourceCard ?? throw new InvalidOperationException("Only an ability of a card sacrifices its source.");
            return PaymentOffer.SacrificeUnless(payer, mana, source, otherCosts: other) with
            {
                AtStake = context.Resolution.SourceIsStillThatPermanent(source)
                    && ReferenceEquals(source.Controller, context.Controller) ? source : null,
            };
        }

        internal override async ValueTask Resolve(EffectContext context)
        {
            if (context.SourceCard is not { } source) return;
            if (AtEndOfCombat)
            {
                var (card, original) = Object.NamedObject(context);
                var about = card is not null && original is { } reference
                    ? Abilities.About.Objects(new Abilities.TriggeringObject(card, reference)) : Abilities.About.Objects();
                CombatFate.Schedule(context.Resolution, source, about);
            }
            else
                await Fx.SacrificeIfYouControlAsync(context.Resolution, source, context.Controller).ConfigureAwait(false);
        }
    }
}
