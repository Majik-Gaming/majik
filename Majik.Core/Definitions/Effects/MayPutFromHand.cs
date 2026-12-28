using Majik.Core.Abilities;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Decisions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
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
        internal override TriggerOffer EventAmountNeeds
        {
            get
            {
                var needs = (MaximumManaValue?.EventAmountOffer ?? TriggerOffer.None)
                    | (MaximumCount?.EventAmountOffer ?? TriggerOffer.None);
                if (AdditionalCounters.Count != 0)
                    foreach (var rider in AdditionalCounters) needs |= rider.Amount.EventAmountOffer;
                return needs;
            }
        }

        /// <summary>Only the bound and the maximum can be the announced X. The amounts of <see cref="AdditionalCounters"/> are
        /// counts of their own, whatever letter the words print, and an entry with a bound or a maximum has no such counters
        /// (<see cref="HandEntryCounterWords"/>).</summary>
        internal override bool ReadsAnnouncedX => MaximumManaValue is QuantityDef.X || MaximumCount is QuantityDef.X;

        /// <summary>The entry records the ability that made it, for a trigger that says "unless it was put onto the
        /// battlefield with this ability".</summary>
        public bool StampsEntry { get; init; }

        /// <summary>"Tapped and attacking": the card enters tapped and joins the current combat without having been declared
        /// (CR 110.5b, 508.4); its controller chooses what it attacks. With no combat to join it enters tapped only
        /// (CR 508.4a). The entry is not stamped with the ability.</summary>
        public bool EntersTappedAndAttacking { get; init; }

        /// <summary>"Tapped": the card enters tapped (CR 110.5b). Never with <see cref="EntersTappedAndAttacking"/>, which
        /// says it already.</summary>
        public bool EntersTapped { get; init; }

        /// <summary>"Up to ...": choose at most this many cards. A preceding "where X is" binding supplies X when the
        /// surrounding instructions begin (CR 608.2h). The chosen cards enter together (CR 101.4, 613.7m).
        /// Null for "a card". Such an entry neither records its ability nor attacks.</summary>
        public QuantityDef? MaximumCount { get; init; }

        /// <summary>Independent placements of one entry effect. Their amounts are fixed once, before the card is chosen (CR 608.2h).
        /// All conditions read the same proposed permanent, after the copy and back-face steps and any other replacement already
        /// applied (CR 614.5, 614.12, 616.1): the charge counters given here can turn on station (CR 722.2b), but not this effect's
        /// own creature condition. Each kind then goes through the ordinary counter replacements (CR 122.6, 614.16).</summary>
        public Seq<EntryCounterDef> AdditionalCounters { get; init; }

        /// <summary>The haste given to the single permanent after it enters (CR 400.7, 611.2a, 611.2c, 613.1f).
        /// Null means no grant. This duration reads neither announced X nor an event amount.</summary>
        public DurationDef? HasteDuration { get; init; }

        internal override bool HasChapterGame => HandEntryCounterWords.IsChapterEntry(this);

        internal override BotIntent Intent => BotIntent.CheatIntoPlay;

        /// <summary>The cards of <paramref name="you"/>'s hand the instruction may put in now, within <paramref name="cap"/>.</summary>
        internal IEnumerable<Card> Eligible(Player you, int? cap) =>
            you.Zones.Hand.CardsView.OfType<Card>().Where(card => IsEligible(card, you, cap));

        internal bool IsEligible(Card card, Player you, int? cap)
        {
            IReadOnlySet<ManaColor>? colors = null;
            // CR 614.17: a card that may not enter is not one that can be put onto the battlefield.
            return What.Matches(card, ref colors) && (cap is null || SpellManaValue.Of(card) <= cap)
                && !ZoneService.EntryIsProhibited(card, you);
        }

        // CR 400.2: read by the player who would activate it, of their own hand. A bound the board sets is left to resolution.
        internal override Func<GameContext, object, bool> WouldChangeSource => (game, _) =>
            Eligible(game.Self, (MaximumManaValue as QuantityDef.Fixed)?.Value).Any();

        internal override string? SourceIn(DefinitionSourceWriter writer)
        {
            if (SpellCostReductionFamily.SourceOf(What, writer.Namespaces) is not { } what) return null;
            if (EntersTappedAndAttacking && (StampsEntry || EntersTapped || AdditionalCounters.Count != 0)) return null;
            if (MaximumCount is not null && (StampsEntry || EntersTappedAndAttacking)) return null;
            if (HasteDuration is not null && !HandEntryHasteWords.IsSupported(this)) return null;
            var fields = new List<string>(2);
            if (HasteDuration is { } duration)
            {
                var haste = duration == DurationDef.Indefinite
                    ? writer.Using("Majik.Core.Layers", "DurationDef.Indefinite") : writer.Duration(duration);
                if (haste is null) return null;
                fields.Add($"HasteDuration = {haste}");
            }
            if (StampsEntry) fields.Add("StampsEntry = true");
            if (EntersTappedAndAttacking) fields.Add("EntersTappedAndAttacking = true");
            if (EntersTapped) fields.Add("EntersTapped = true");
            if (MaximumCount is not null)
            {
                if (MaximumCount.SourceIn(writer) is not { } count) return null;
                fields.Add($"MaximumCount = {count}");
            }
            if (AdditionalCounters.Count != 0)
            {
                var counters = new List<string>(AdditionalCounters.Count);
                foreach (var rider in AdditionalCounters)
                {
                    if (rider.SourceIn(writer) is not { } source) return null;
                    counters.Add(source);
                }
                fields.Add($"AdditionalCounters = Seq.Of({string.Join(", ", counters)})");
            }
            var initializer = fields.Count == 0 ? "" : $" {{ {string.Join(", ", fields)} }}";

            if (MaximumManaValue is null) return $"new EffectDef.MayPutFromHand({what}){initializer}";
            return MaximumManaValue.SourceIn(writer) is { } bound
                ? $"new EffectDef.MayPutFromHand({what}, {bound}){initializer}" : null;
        }

        internal override ValueTask Resolve(EffectContext context) => ResolveEntry(context, outcome: null);

        /// <summary>The actual entrant for a subsequent instruction such as a delayed trigger (CR 400.7, 603.7c).
        /// Null if the optional entry was declined, failed, or moved somewhere else (CR 609.3, 614.6).</summary>
        internal async ValueTask<TriggeringObject?> ResolveWithEntrant(EffectContext context, EntrantAtNextEndStep? delayed = null)
        {
            var outcome = new EntryOutcome(delayed);
            await ResolveEntry(context, outcome).ConfigureAwait(false);
            return outcome.Entrant;
        }

        private sealed class EntryOutcome(EntrantAtNextEndStep? delayed)
        {
            internal EntrantAtNextEndStep? Delayed { get; } = delayed;
            internal TriggeringObject? Entrant { get; set; }
        }

        private async ValueTask ResolveEntry(EffectContext context, EntryOutcome? outcome)
        {
            var you = context.Controller;
            var resolution = context.Resolution;
            if (you.HasLost) return;
            if (HasteDuration is not null && !HandEntryHasteWords.IsSupported(this))
                throw new NotSupportedException("A haste grant requires a single nonattacking, unstamped entry and a supported duration.");
            if (outcome is not null && (MaximumCount is not null || EntersTappedAndAttacking))
                throw new NotSupportedException("This entry cannot report a single entrant.");
            if (EntersTappedAndAttacking && (StampsEntry || AdditionalCounters.Count != 0))
                throw new NotSupportedException("An attacking entry uses neither an ability stamp nor conditional counters.");

            var cap = MaximumManaValue?.Evaluate(context);
            if (MaximumCount is { } most)
            {
                await PutSeveral(context, most.Evaluate(context), cap).ConfigureAwait(false);
                return;
            }

            var allowed = Eligible(you, cap).ToDictionary(card => card, card => card.Ref);
            if (allowed.Count == 0) return;

            var counters = EntryCounters.ForInstruction(AdditionalCounters, context);
            var answer = await resolution.Decisions.MayFromHandAsync(you,
                    HandEntryPolicy.WithEntryPreview([.. allowed.Keys], counters, HasteDuration is not null && !EntersTapped,
                        delayed: outcome?.Delayed), Intent, resolution.Ct,
                    HandEntryEffectFamily.Question(this, limit: null))
                .ConfigureAwait(false);
            if (you.HasLost || answer is not Card chosen || !allowed.TryGetValue(chosen, out var reference)
                || chosen.Ref != reference || chosen.Zone != ZoneType.Hand || !you.Zones.Hand.CardsView.Contains(chosen)
                || !IsEligible(chosen, you, cap)) return;

            if (EntersTappedAndAttacking)
            {
                if (chosen is Permanent entrant)
                    await EntersAttacking.PutAsync(resolution, entrant, ZoneType.Hand, you).ConfigureAwait(false);
                return;
            }

            // CR 603.3a, 707.10: "this ability" is the source object and its copy effect, whoever controls the firing.
            PutWithAbility? putWith = StampsEntry && resolution.SourceObject is { } source
                ? new PutWithAbility(source, resolution.CopyEffect) : null;
            ZoneMove[] entries = [Move(chosen, you, putWith)];
            if (outcome is null && HasteDuration is null)
                await ZoneService.PutOntoBattlefieldAsync(entries, resolution, counters).ConfigureAwait(false);
            else
                await FinishReportedEntry(entries, chosen, resolution, counters, outcome).ConfigureAwait(false);
        }

        private async ValueTask FinishReportedEntry(IReadOnlyList<ZoneMove> entries, Card chosen, ResolutionContext resolution,
            EntryCounters.ConditionalEntryCounters? counters, EntryOutcome? outcome)
        {
            var moves = await ZoneService.PutOntoBattlefieldReportingAsync(entries, resolution, counters).ConfigureAwait(false);
            if (moves.Count != 1 || moves[0] is not { From: ZoneType.Hand, To: ZoneType.Battlefield, Result: { } result })
                return;

            if (HasteDuration is { } duration
                && TrackedObject.OnBattlefield(chosen, result) is { ActiveEffects: { } effects } permanent)
            {
                if (duration == DurationDef.UntilEndOfTurn) GrantKeywords.GrantTo(permanent, "Haste");
                else effects.Register(AbilityEffects.Grant(permanent, "Haste"), resolution);
            }
            if (outcome is not null) outcome.Entrant = new TriggeringObject(chosen, result);
        }

        // The one entry of every card but an attacking one: several enter at the same time (CR 101.4, 603.6a, 613.7m), and
        // a replacement or a choice is asked for each (CR 614.12).
        private ZoneMove Move(Card card, Player you, PutWithAbility? putWith) =>
            new(card, ZoneType.Battlefield, you, EntersTapped)
            {
                ExpectedObject = card.Ref,
                PutWith = putWith,
            };

        private async ValueTask PutSeveral(EffectContext context, int most, int? cap)
        {
            if (most <= 0) return;
            var you = context.Controller;
            var resolution = context.Resolution;
            if (StampsEntry || EntersTappedAndAttacking)
                throw new NotSupportedException("An entry of several cards records no ability and does not attack.");

            var offered = Eligible(you, cap).ToList<ICard>();
            var limit = Math.Min(most, offered.Count);
            if (limit <= 0) return;

            var counters = EntryCounters.ForInstruction(AdditionalCounters, context);
            var held = HeldChoiceCards.Capture(offered);
            var choice = new ChooseSome<ICard>(you,
                new DecisionContext(DecisionReason.FromHand, HandEntryEffectFamily.Question(this, limit))
                {
                    View = resolution.Game?.AsSeenBy(you),
                    Intent = Intent,
                    Chooser = you,
                },
                HandEntryPolicy.WithEntryPreview(offered, counters), 0, limit);
            var answer = await resolution.Decisions.Ask(choice, resolution.Ct).ConfigureAwait(false);
            if (you.HasLost || answer is null) return;

            // CR 400.7: only an object that is still the one offered enters.
            var here = new HashSet<ICard>(held.StillHere(), ReferenceEqualityComparer.Instance);
            here.IntersectWith(you.Zones.Hand.CardsView);
            var entries = answer.OfType<Card>()
                .Where(card => here.Contains(card) && card.Zone == ZoneType.Hand && IsEligible(card, you, cap))
                .Select(card => Move(card, you, putWith: null)).ToList();
            await ZoneService.PutOntoBattlefieldAsync(entries, resolution, counters).ConfigureAwait(false);
        }
    }
}
