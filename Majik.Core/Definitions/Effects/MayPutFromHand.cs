using Majik.Core.Abilities;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Decisions;
using Majik.Core.Rules;
using Majik.Core.Services;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>"You may put a (kind of card) from your hand onto the battlefield" (CR 400.2, 608.2d): the controller
    /// privately chooses one card of that kind, within the mana value bound if there is one (CR 202.3, X is 0 in a hand), and
    /// the instruction puts it onto the battlefield with the normal entry and replacement rules (CR 303.4f, 614). The one
    /// node for this choice: a line that says more about the entry adds a field here.</summary>
    /// <param name="What">The kind of card, read from its characteristics in the hand.</param>
    /// <param name="MaximumManaValue">"With mana value ... or less", read once as the instruction begins; null when the
    /// line states no bound.</param>
    public sealed record MayPutFromHand(CostSpellFilter What, QuantityDef? MaximumManaValue = null) : EffectDef
    {
        /// <summary>The entry records the ability that made it, for a trigger that says "unless it was put onto the
        /// battlefield with this ability".</summary>
        public bool StampsEntry { get; init; }

        /// <summary>"Tapped and attacking": the card enters tapped and joins the current combat without having been declared
        /// (CR 110.5b, 508.4); its controller chooses what it attacks. With no combat to join it enters tapped only
        /// (CR 508.4a). The entry is not stamped with the ability.</summary>
        public bool EntersTappedAndAttacking { get; init; }

        /// <summary>"... for each": any number of cards up to this many, read once as the instruction begins (CR 608.2h),
        /// all put onto the battlefield at the same time (CR 101.4, 613.7m). Null for "a card". Such an entry neither
        /// records its ability nor attacks.</summary>
        public QuantityDef? MaximumCount { get; init; }

        internal override BotIntent Intent => BotIntent.CheatIntoPlay;

        internal override string? SourceIn(DefinitionSourceWriter writer)
        {
            if (SpellCostReductionFamily.SourceOf(What, writer.Namespaces) is not { } what) return null;
            if (StampsEntry && EntersTappedAndAttacking) return null;
            if (MaximumCount is not null && (StampsEntry || EntersTappedAndAttacking)) return null;
            var stamps = StampsEntry ? " { StampsEntry = true }"
                : EntersTappedAndAttacking ? " { EntersTappedAndAttacking = true }" : "";
            if (MaximumCount is not null)
            {
                if (MaximumCount.SourceIn(writer) is not { } count) return null;
                stamps = $" {{ MaximumCount = {count} }}";
            }

            if (MaximumManaValue is null) return $"new EffectDef.MayPutFromHand({what}){stamps}";
            return MaximumManaValue.SourceIn(writer) is { } bound
                ? $"new EffectDef.MayPutFromHand({what}, {bound}){stamps}" : null;
        }

        internal override async ValueTask Resolve(EffectContext context)
        {
            var you = context.Controller;
            var resolution = context.Resolution;
            if (you.HasLost) return;

            var cap = MaximumManaValue?.Evaluate(context);
            bool Eligible(Card card)
            {
                IReadOnlySet<ManaColor>? colors = null;
                return What.Matches(card, ref colors) && (cap is null || SpellManaValue.Of(card) <= cap);
            }

            if (MaximumCount is { } most)
            {
                await PutSeveral(context, most.Evaluate(context), Eligible).ConfigureAwait(false);
                return;
            }

            var hand = you.Zones.Hand;
            var allowed = hand.CardsView.OfType<Card>().Where(Eligible).ToDictionary(card => card, card => card.Ref);
            if (allowed.Count == 0) return;

            var answer = await resolution.Decisions.MayFromHandAsync(you, [.. allowed.Keys], Intent, resolution.Ct)
                .ConfigureAwait(false);
            if (you.HasLost || answer is not Card chosen || !allowed.TryGetValue(chosen, out var reference)
                || chosen.Ref != reference || chosen.Zone != ZoneType.Hand || !hand.CardsView.Contains(chosen)
                || !Eligible(chosen)) return;

            if (EntersTappedAndAttacking)
            {
                if (StampsEntry) throw new NotSupportedException("An attacking entry records no ability.");
                if (chosen is Permanent entrant)
                    await EntersAttacking.PutAsync(resolution, entrant, ZoneType.Hand, you).ConfigureAwait(false);
                return;
            }

            // CR 603.3a, 707.10: "this ability" is the source object and its copy effect, whoever controls the firing.
            var entry = StampsEntry && resolution.SourceObject is { } source
                ? ZoneService.PutOntoBattlefieldWithAsync(chosen, you, resolution, new(source, resolution.CopyEffect))
                : ZoneService.PutOntoBattlefieldAsync(chosen, you, resolution);
            await entry.ConfigureAwait(false);
        }

        private async ValueTask PutSeveral(EffectContext context, int most, Func<Card, bool> eligible)
        {
            var you = context.Controller;
            var resolution = context.Resolution;
            if (StampsEntry || EntersTappedAndAttacking)
                throw new NotSupportedException("An entry of several cards records no ability and does not attack.");

            var hand = you.Zones.Hand;
            // CR 614.17: a card that may not enter is not one that can be put onto the battlefield.
            var offered = hand.CardsView.OfType<Card>()
                .Where(card => eligible(card) && !ZoneService.EntryIsProhibited(card, you))
                .ToList<ICard>();
            var limit = Math.Min(most, offered.Count);
            if (limit <= 0) return;

            var held = HeldChoiceCards.Capture(offered);
            var choice = new ChooseSome<ICard>(you,
                new DecisionContext(DecisionReason.FromHand,
                    limit == 1 ? "Choose up to one card in your hand to put onto the battlefield."
                        : $"Choose up to {limit} cards in your hand to put onto the battlefield.")
                {
                    View = resolution.Game?.AsSeenBy(you),
                    Intent = Intent,
                    Chooser = you,
                },
                offered, 0, limit);
            var answer = await resolution.Decisions.Ask(choice, resolution.Ct).ConfigureAwait(false);
            if (you.HasLost || answer is null) return;

            // CR 400.7: only an object that is still the one offered enters.
            var here = held.StillHere();
            var entries = answer.OfType<Card>()
                .Where(card => here.Contains(card) && card.Zone == ZoneType.Hand && hand.CardsView.Contains(card) && eligible(card))
                .Select(card => new ZoneMove(card, ZoneType.Battlefield, you) { ExpectedObject = card.Ref })
                .ToList();
            await ZoneService.PutOntoBattlefieldAsync(entries, resolution).ConfigureAwait(false);
        }
    }
}
