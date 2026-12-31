using System.Collections.Immutable;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.Costs;
using Majik.Core.Combat;
using Majik.Core.Decisions;
using Majik.Core.Events;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.Services;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    public enum LookDestination { Hand, Graveyard, Top, Bottom, ExileForPlay, Exile, Battlefield }

    public enum LookRemainder { Stay, ChosenBottom, RandomBottom, Exile, ToGraveyard, ChosenTop, ToHand }

    // Stored effects project into the same selection, independently of their persisted spelling.
    internal readonly record struct LibrarySelection(int Count, CostSpellFilter? Kind, bool RevealPrefix, LookRemainder Rest,
        int Min = 0, int Max = 1, bool OrderAfterTake = false)
    {
        internal LookDestination Destination { get; init; }
        internal bool RememberOrder { get; init; }
        internal bool TakeAll { get; init; }
        internal Seq<CostSpellFilter> Slots { get; init; }
        internal int? MaximumPower { get; init; }
        internal int? MaximumManaValue { get; init; }
        internal BattlefieldEntry Entry { get; init; }
        internal int? MinimumPower { get; init; }
        internal int? TotalManaValue { get; init; }
        internal bool RemainderIncludesFailedEntries { get; init; }
        internal TopHandSlot HandSlot { get; init; }
        internal CostSpellFilter? HandKind { get; init; }
        internal bool RevealChosen { get; init; }
        internal string? PrintedPrompt { get; init; }
        internal bool SkipEmptyChoice { get; init; }
        internal bool SingleCard { get; init; }
        internal LookRemainder SingleRest { get; init; }
        internal bool MayMoveSingleRest { get; init; }

        internal static IEnumerable<ICard> Prefix(Players.Player player, int count) =>
            player.Zones.Library.CardsView.Take(count);

        internal async ValueTask<LibrarySelectionResult> Resolve(EffectContext context, Player? libraryPlayer = null, bool reportMoves = true)
        {
            var disposition = Rest;
            var orderAfterTake = OrderAfterTake;
            var publicPrefix = RevealPrefix;
            var kind = Kind;
            var min = Min;
            var max = Max;
            var controller = context.Controller;
            var player = libraryPlayer ?? controller;
            var destination = Destination;
            var rememberOrder = RememberOrder;
            var singleRest = SingleRest;
            var mayMoveSingleRest = MayMoveSingleRest;
            var resolution = context.Resolution;
            var decisions = resolution.DecisionsOf(controller);
            if (!StillPlaying()) return LibrarySelectionResult.Empty;
            var prefix = Prefix(player, Count).ToArray();
            if (prefix.Length == 0) return LibrarySelectionResult.Empty;
            var originals = prefix.ToDictionary<ICard, ICard, ObjectRef?>(card => card, card => (card as Card)?.Ref,
                ReferenceEqualityComparer.Instance);
            var reason = context.SourceName is { Length: > 0 } source ? source : "Reveal";
            using var showing = RevealAndChoose.ShowLibraryCards(controller, prefix, reason, publicPrefix);
            if (!publicPrefix && (rememberOrder || SingleCard || SkipEmptyChoice))
                LookAt.Publish(ResolvingGame.EventBus(resolution, null), controller, player, ZoneType.Library, prefix, reason);
            var shown = prefix.Where(IsOriginal).ToArray();
            if (shown.Length == 0 || !StillPlaying()) return LibrarySelectionResult.Empty;
            if (SingleCard) HiddenZoneReveals.RememberLibraryOrder(shown, controller);
            var handSlot = HandSlot;
            var handKind = HandKind;
            ICard? toHand = null;
            var battlefield = destination == LookDestination.Battlefield;
            var gameView = battlefield ? resolution.Game?.AsSeenBy(controller) : resolution.Game;
            if (handSlot == TopHandSlot.BeforeEntry)
            {
                toHand = await ChooseHand(optional: true).ConfigureAwait(false);
                await MoveHand().ConfigureAwait(false);
                toHand = null;
                if (!StillPlaying()) return LibrarySelectionResult.Empty;
                shown = shown.Where(IsOriginal).ToArray();
            }

            var power = MaximumPower;
            var minimumPower = MinimumPower;
            var totalManaValue = TotalManaValue;
            var manaValue = MaximumManaValue;
            var slotKinds = Slots;
            var slots = slotKinds.Count == 0 ? null : new TopLibrarySlots(shown, slotKinds.Count,
                (slot, card) => CardKindPhrase.Matches(slotKinds[slot], card));
            var eligible = slots is not null ? shown.Where(slots.Includes).ToArray()
                : kind is null && power is null && manaValue is null && !battlefield ? shown : shown.Where(Matches).ToArray();
            var takeAll = TakeAll;
            var skipEmptyChoice = SkipEmptyChoice || SingleCard;
            var revealsChosen = !publicPrefix && !battlefield && (RevealChosen || kind is not null);

            // The power is what the card's own abilities make it in the library, and X in its mana cost is zero (CR 208.2a, 202.3e).
            bool Matches(ICard card) => (kind is null || CardKindPhrase.Matches(kind, card))
                && (power is null && minimumPower is null || TargetCandidateService.PowerAndToughness(card) is { Power: var p }
                    && (power is null || p <= power) && (minimumPower is null || p >= minimumPower))
                && (manaValue is null || SpellManaValue.Of(card) <= manaValue)
                && (totalManaValue is null || SpellManaValue.Of(card) <= totalManaValue)
                && (!battlefield || IsOriginal(card) && ZoneService.CanOfferBattlefieldEntry(card, controller));
            var own = controller == player;
            var takesAway = destination is LookDestination.Graveyard or LookDestination.Exile or LookDestination.Bottom;
            var view = takesAway || destination == LookDestination.Hand || own || battlefield
                ? gameView?.ForLibraryDistribution(new LibraryDistributionPick(false, [])
                    { ToHandFromTop = !takesAway && !battlefield, TakesAway = takesAway, ToBattlefield = battlefield, FromTop = battlefield })
                : gameView;
            var label = PrintedPrompt ?? (SingleCard ? "Reveal it and put it into your hand?"
                : kind is null ? Question(destination, own ? "your" : player.Name + "'s", max)
                : publicPrefix ? $"Put {CardKindPhrase.Print(kind)} card into your hand"
                : $"Reveal {CardKindPhrase.Print(kind)} card");
            var decisionContext = resolution.ForObject(new DecisionContext(
                publicPrefix ? DecisionReason.FromRevealed : DecisionReason.LookedAt, label)
            {
                View = view,
                Intent = battlefield ? BotIntent.CheatIntoPlay
                    : !publicPrefix && destination is LookDestination.Hand or LookDestination.Top ? BotIntent.Tutor : BotIntent.None,
            });

            var entry = Entry;
            var includeFailed = RemainderIncludesFailedEntries;
            var budget = totalManaValue is { } limit ? new LibraryManaBudget(limit) : null;
            IReadOnlyList<ICard> picked;
            if (takeAll) picked = eligible;
            else if (skipEmptyChoice && eligible.Length == 0) picked = [];
            else if (decisions is null && kind is not null && min == 0 && max == 1)
                picked = eligible.Take(1).ToArray();
            else if (eligible.Length <= min && !(kind is not null && min == 0) || max == 0 || decisions is null)
                picked = eligible.Take(min).ToArray();
            else if (max == 1 && slots is null)
                picked = await decisions.Ask(OfferOne(shown, eligible), resolution.Ct).ConfigureAwait(false) is { } one ? [one] : [];
            else
                picked = await decisions.Ask(OfferSome(shown, eligible), resolution.Ct).ConfigureAwait(false);

            resolution.Ct.ThrowIfCancellationRequested();
            if (!StillPlaying()) return LibrarySelectionResult.Empty;
            var chosen = new HashSet<ICard>(picked.Where(card => IsOriginal(card) && (!battlefield || Matches(card))),
                ReferenceEqualityComparer.Instance);
            if (budget is not null && !budget.Check(chosen).IsLegal) chosen.Clear();
            foreach (var card in eligible)
            {
                if (chosen.Count >= min) break;
                if (IsOriginal(card) && (!battlefield || Matches(card))) chosen.Add(card);
            }

            if (handSlot == TopHandSlot.WithEntry)
            {
                toHand = await ChooseHand(optional: true, excluded: chosen).ConfigureAwait(false);
                if (!StillPlaying()) return LibrarySelectionResult.Empty;
            }

            if (revealsChosen)
                foreach (var card in chosen)
                    LibrarySearch.PublishRevealIfRequested(controller, card, context.SourceName);
            if (!StillPlaying()) return LibrarySelectionResult.Empty;

            // The complement is fixed by the choice, even when the chosen card's move is replaced (CR 614.6).
            var rest = Remaining();
            IReadOnlyList<ICard> bottom = [];
            if (disposition == LookRemainder.ChosenBottom && !orderAfterTake)
                bottom = await LibraryBottom.ChooseOrderAsync(resolution, controller, rest, showing).ConfigureAwait(false);
            IReadOnlyList<ICard> top = [];
            if (disposition == LookRemainder.ChosenTop && decisions is not null)
                top = await decisions.ChooseLookedOrderAsync(controller, view, rest,
                    own ? "Put the rest on top of your library in any order"
                        : $"Put the rest on top of {player.Name}'s library in any order",
                    () => StillPlaying() && rest.All(IsOriginal), resolution.Ct, resolution).ConfigureAwait(false);
            resolution.Ct.ThrowIfCancellationRequested();
            if (!StillPlaying()) return LibrarySelectionResult.Empty;

            var chosenZone = destination switch
            {
                LookDestination.Battlefield => ZoneType.Battlefield,
                LookDestination.Hand => ZoneType.Hand,
                LookDestination.Graveyard => ZoneType.Graveyard,
                LookDestination.Exile => ZoneType.Exile,
                _ => ZoneType.Library,
            };
            var moves = new List<ZoneMove>();
            foreach (var card in shown)
            {
                if (!IsOriginal(card)) continue;
                if (ReferenceEquals(card, toHand)) moves.Add(Move(card, ZoneType.Hand));
                else if (chosen.Contains(card))
                {
                    if (chosenZone != ZoneType.Library)
                        moves.Add(battlefield
                            ? new ZoneMove(card, chosenZone, controller, entry != BattlefieldEntry.Untapped) { ExpectedObject = originals[card] }
                            : Move(card, chosenZone));
                }
                else if (!orderAfterTake || !battlefield) AddRemainder(moves, card);
            }

            IReadOnlyList<CommittedZoneMove> moved = [];
            if (ZoneServiceRegistry.Get(player) is { } zones)
            {
                Action? arrange = !orderAfterTake
                    && (rememberOrder || chosenZone == ZoneType.Library || disposition is LookRemainder.ChosenTop
                        or LookRemainder.ChosenBottom or LookRemainder.RandomBottom)
                    ? ArrangeLibrary : null;
                if (entry == BattlefieldEntry.Attacking && moves is [{ Card: Permanent entrant }])
                    await EntersAttacking.PutAsync(resolution, entrant, ZoneType.Library, controller).ConfigureAwait(false);
                else if (reportMoves)
                    moved = await zones.MoveCardsReportingAsync(moves, resolution, arrange,
                        stillAllowed: battlefield ? card => !controller.HasLost : null).ConfigureAwait(false);
                else
                    await zones.MoveCardsToAsync(moves, resolution, arrange).ConfigureAwait(false);
            }
            else
            {
                ArrangeLibrary();
                if (battlefield) await ZoneService.MoveCardsOfAsync(player, moves, resolution).ConfigureAwait(false);
                else ZoneService.MoveNonbattlefieldCards(moves);
                if (reportMoves)
                    moved = moves.Where(move => move.Card.Zone == move.To && move.ExpectedObject.HasValue)
                        .Select(move => new CommittedZoneMove(move.ExpectedObject!.Value, ZoneType.Library, move.To, (move.Card as Card)?.Ref))
                        .ToArray();
            }

            if (SingleCard && SingleRest != LookRemainder.Stay && StillPlaying() && IsOriginal(shown[0]))
                await MoveSingleRest(shown[0]).ConfigureAwait(false);

            if (StillPlaying() && orderAfterTake)
            {
                if (handSlot == TopHandSlot.IfNoEntry && !moved.Any(move => move.To == ZoneType.Battlefield))
                {
                    toHand = await ChooseHand(optional: false).ConfigureAwait(false);
                    await MoveHand().ConfigureAwait(false);
                }
                if (battlefield) rest = Remaining(includeFailed || handSlot == TopHandSlot.IfNoEntry);
                if (disposition == LookRemainder.ChosenBottom)
                    await LibraryBottom.PutInChosenOrderAsync(resolution, player, rest, showing).ConfigureAwait(false);
                else if (disposition == LookRemainder.RandomBottom)
                    LibraryBottom.PutInRandomOrder(player, rest, showing);
                else if (battlefield && StillPlaying())
                {
                    var remainingMoves = new List<ZoneMove>();
                    foreach (var card in rest) AddRemainder(remainingMoves, card);
                    await ZoneService.MoveCardsOfAsync(player, remainingMoves, resolution).ConfigureAwait(false);
                }
            }

            return new LibrarySelectionResult([.. chosen.Select(card => originals[card]).OfType<ObjectRef>()],
                revealsChosen && chosen.Count != 0, [.. moved], [.. rest.Select(card => originals[card]).OfType<ObjectRef>()]);

            async ValueTask MoveSingleRest(ICard card)
            {
                var toGraveyard = singleRest == LookRemainder.ToGraveyard;
                if (mayMoveSingleRest && decisions is not null)
                {
                    var question = toGraveyard ? "Put it into your graveyard?" : "Put it on the bottom of your library?";
                    var prompt = resolution.ForObject(new Players.Agents.BotPolicies.TopCardWorth.RestOffer(question));
                    ChooseOne<ICard> Offer() => new(controller, prompt, [card], Optional: true)
                    {
                        Shown = [card],
                        RebuildAfterDeparture = _ => StillPlaying() && IsOriginal(card) ? Offer() : null,
                    };
                    if (await decisions.Ask(Offer(), resolution.Ct).ConfigureAwait(false) is null
                        || !StillPlaying() || !IsOriginal(card)) return;
                }

                if (toGraveyard)
                {
                    if (ZoneServiceRegistry.Get(player) is { } service)
                        await service.MoveCardsToAsync([new ZoneMove(card, ZoneType.Graveyard)
                            { ExpectedObject = originals[card] }], resolution).ConfigureAwait(false);
                    else
                        ZoneService.MoveNonbattlefieldCards([card], ZoneType.Graveyard);
                }
                else ScryAction.Arrange(player, [], [card]);
            }

            ICard[] Remaining(bool includeChosen = false) => shown.Where(card => IsOriginal(card)
                && !ReferenceEquals(card, toHand) && (includeChosen || !chosen.Contains(card))).ToArray();

            ZoneMove Move(ICard card, ZoneType to) => new(card, to) { ExpectedObject = originals[card] };

            void AddRemainder(List<ZoneMove> plan, ICard card)
            {
                if (disposition is LookRemainder.ToGraveyard or LookRemainder.Exile or LookRemainder.ToHand)
                    plan.Add(Move(card, disposition == LookRemainder.ToGraveyard ? ZoneType.Graveyard
                        : disposition == LookRemainder.ToHand ? ZoneType.Hand : ZoneType.Exile));
            }

            async ValueTask<ICard?> ChooseHand(bool optional, HashSet<ICard>? excluded = null)
            {
                if (!StillPlaying()) return null;
                var handContext = resolution.ForObject(new DecisionContext(
                    publicPrefix ? DecisionReason.FromRevealed : DecisionReason.LookedAt,
                    handKind is null ? "Choose a card to put into your hand"
                        : $"Choose {CardKindPhrase.Print(handKind)} card to put into your hand")
                {
                    View = gameView?.ForLibraryDistribution(new LibraryDistributionPick(false, []) { ToHandFromTop = true }),
                    Intent = BotIntent.Tutor,
                });
                var offer = HandOffer();
                if (offer.Options.Count == 0 || offer.Options.Count == 1 && !optional || decisions is null)
                    return optional ? null : offer.Options.FirstOrDefault();
                var answer = await decisions.Ask(offer, resolution.Ct).ConfigureAwait(false);
                return StillPlaying() && answer is not null && IsOriginal(answer) ? answer : null;

                ChooseOne<ICard> HandOffer()
                {
                    var available = shown.Where(card => IsOriginal(card) && excluded?.Contains(card) != true).ToArray();
                    return new(controller, handContext, available.Where(card => handKind is null
                        || CardKindPhrase.Matches(handKind, card)).ToArray(), Optional: optional)
                    {
                        Shown = available,
                        RebuildAfterDeparture = _ => StillPlaying() ? HandOffer() : null,
                    };
                }
            }

            ValueTask MoveHand() => toHand is not null && IsOriginal(toHand) && StillPlaying()
                ? ZoneService.MoveCardsOfAsync(player, [Move(toHand, ZoneType.Hand)], resolution)
                : ValueTask.CompletedTask;

            void ArrangeLibrary()
            {
                if (!StillPlaying() || orderAfterTake) return;
                if (destination == LookDestination.Top) top = shown.Where(card => chosen.Contains(card) && IsOriginal(card)).ToArray();
                else if (disposition == LookRemainder.ChosenTop) top = top.Where(IsOriginal).ToArray();
                if (destination == LookDestination.Bottom) bottom = shown.Where(card => chosen.Contains(card) && IsOriginal(card)).ToArray();
                else if (disposition == LookRemainder.ChosenBottom) bottom = bottom.Where(IsOriginal).ToArray();
                if (top.Count != 0 || bottom.Count != 0) ScryAction.Arrange(player, top, bottom);
                if (disposition == LookRemainder.RandomBottom)
                    LibraryBottom.PutInRandomOrder(player, rest, showing);
                if (rememberOrder)
                {
                    var ordered = new HashSet<ICard>(top, ReferenceEqualityComparer.Instance);
                    HiddenZoneReveals.RememberLibraryOrder(player.Zones.Library.CardsView.Take(prefix.Length)
                        .TakeWhile(card => ordered.Contains(card) || originals.ContainsKey(card) && IsOriginal(card)).ToArray(), controller);
                    // A card put on the bottom is known there too.
                    if (destination == LookDestination.Bottom) HiddenZoneReveals.RememberLibraryOrder(bottom, controller);
                }
            }

            ChooseOne<ICard> OfferOne(ICard[] cards, ICard[] options) =>
                new(controller, decisionContext, options, Optional: min == 0)
                {
                    Shown = cards,
                    RebuildAfterDeparture = _ => StillPlaying()
                        ? OfferOne(shown.Where(IsOriginal).ToArray(), eligible.Where(card => IsOriginal(card) && (!battlefield || Matches(card))).ToArray()) : null,
                };

            // CR 609.3. The decision clamps the printed bounds to the surviving eligible objects.
            ChooseSome<ICard> OfferSome(ICard[] cards, ICard[] options) =>
                new(controller, decisionContext, options, min, slots?.Take(options, max).Count ?? max)
                {
                    Shown = cards,
                    LibrarySlots = slots,
                    LibraryManaBudget = budget,
                    RebuildAfterDeparture = _ => StillPlaying()
                        ? OfferSome(shown.Where(IsOriginal).ToArray(),
                            eligible.Where(card => IsOriginal(card) && (!battlefield || Matches(card))).ToArray()) : null,
                };

            bool StillPlaying() => player.IsInGame && controller.IsInGame && (decisions is null || decisions.IsSeated(controller));
            bool IsOriginal(ICard card) => StillLookedAt(showing, card, originals[card]);
        }

        private static string Question(LookDestination destination, string possession, int max) => destination switch
        {
            LookDestination.Graveyard => $"Choose a card to put into {possession} graveyard",
            LookDestination.Exile => "Exile one of these cards",
            LookDestination.Top => $"Choose a card to keep on top of {possession} library",
            LookDestination.Bottom => $"Put the card on the bottom of {possession} library",
            _ => max == 1 ? "Choose a card to put into your hand" : "Choose cards to put into your hand",
        };
    }

    internal readonly record struct LibrarySelectionResult(ImmutableArray<ObjectRef> Chosen, bool RevealedChosen,
        ImmutableArray<CommittedZoneMove> Moves, ImmutableArray<ObjectRef> Remaining)
    {
        internal static LibrarySelectionResult Empty => new([], false, [], []);
        internal bool PutInHand()
        {
            foreach (var move in Moves)
                if (move.To == ZoneType.Hand && Chosen.Contains(move.Original)) return true;
            return false;
        }
    }

    private static bool StillLookedAt(HiddenZoneReveals.Scope showing, ICard card, ObjectRef? original) =>
        showing.Shows(card) && (card as Card)?.Ref == original;

    private static HiddenZoneReveals.Scope? LookAtLibraryTop(EffectContext context, int count, out ICard[] cards)
    {
        var player = context.Controller;
        cards = LibrarySelection.Prefix(player, count).ToArray();
        return cards.Length == 0 ? null : RevealAndChoose.ShowLibraryCards(player, cards, context.SourceName, reveals: false);
    }

    /// <summary>Look privately at a fixed number of cards, then fill the mandatory destinations in order with
    /// one distinct card per slot (CR 401.2, 608.2c, 609.3, 701.20e). The placements form one event.</summary>
    public sealed record LookAndDistribute(int Count, Seq<LookDestination> Destinations) : EffectDef
    {
        public LookRemainder Remainder { get; init; }

        internal override BotIntent Intent => BotIntent.CardAdvantage;

        internal override string SourceIn(DefinitionSourceWriter writer)
        {
            var source = $"new EffectDef.LookAndDistribute({DefinitionLiterals.Number(Count)}, Seq.Of({string.Join(", ",
                Destinations.Select(destination => $"EffectDef.LookDestination.{destination}"))}))";
            return Remainder == LookRemainder.Stay ? source : source + $" {{ Remainder = EffectDef.LookRemainder.{Remainder} }}";
        }

        internal override async ValueTask Resolve(EffectContext context)
        {
            if (Remainder != LookRemainder.Stay && Destinations.Count > 0
                && Destinations.All(destination => destination == LookDestination.Hand))
            {
                _ = await new LibrarySelection(Count, null, false, Remainder, Destinations.Count, Destinations.Count)
                    .Resolve(context).ConfigureAwait(false);
                return;
            }

            var player = context.Controller;
            var resolution = context.Resolution;
            var decisions = resolution.DecisionsOf(player);
            if (!StillPlaying()) return;
            using var looking = LookAtLibraryTop(context, Count, out var cards);
            if (looking is null) return;

            var originals = cards.ToDictionary<ICard, ICard, ObjectRef?>(card => card, card => (card as Card)?.Ref, ReferenceEqualityComparer.Instance);
            var remaining = cards.ToList();
            var moves = new List<ZoneMove>();
            var top = new List<ICard>();
            var bottom = new List<ICard>();
            Card? exiled = null;
            // A short library fills the earlier instructions first (CR 609.3).
            var reserveExile = cards.Length >= Destinations.Count && Destinations.Contains(LookDestination.ExileForPlay);
            for (var slot = 0; slot < Destinations.Count; slot++)
            {
                var destination = Destinations[slot];
                remaining.RemoveAll(card => !IsOriginal(card));
                if (remaining.Count == 0) break;
                var offered = remaining.ToArray();
                var picked = offered.Length == 1 ? offered[0]
                    : await ChooseAsync(destination, offered, reserveExile && remaining.Count >= Destinations.Count - slot)
                        .ConfigureAwait(false);
                resolution.Ct.ThrowIfCancellationRequested();
                if (!StillPlaying()) return;

                // An answer can outlive the object it named. Fill the slot from the surviving looked-at objects.
                if (picked is null || !remaining.Contains(picked) || !IsOriginal(picked))
                    picked = remaining.FirstOrDefault(IsOriginal);
                if (picked is null) break;
                remaining.Remove(picked);

                switch (destination)
                {
                    case LookDestination.Hand:
                    case LookDestination.Graveyard:
                        moves.Add(new ZoneMove(picked, destination == LookDestination.Hand ? ZoneType.Hand : ZoneType.Graveyard)
                            { ExpectedObject = originals[picked] });
                        break;
                    case LookDestination.Top:
                        top.Add(picked);
                        break;
                    case LookDestination.Bottom:
                        bottom.Add(picked);
                        break;
                    case LookDestination.ExileForPlay:
                        exiled = picked as Card;
                        moves.Add(new ZoneMove(picked, ZoneType.Exile) { ExpectedObject = originals[picked] });
                        break;
                }
            }

            if (Remainder == LookRemainder.ChosenBottom)
            {
                var order = await LibraryBottom.ChooseOrderAsync(resolution, player, remaining.Where(IsOriginal), looking)
                    .ConfigureAwait(false);
                resolution.Ct.ThrowIfCancellationRequested();
                if (!StillPlaying()) return;
                bottom.AddRange(order);
            }

            else if (Remainder is LookRemainder.Exile or LookRemainder.ToGraveyard)
            {
                var destination = Remainder == LookRemainder.Exile ? ZoneType.Exile : ZoneType.Graveyard;
                moves.AddRange(remaining.Where(IsOriginal)
                    .Select(card => new ZoneMove(card, destination) { ExpectedObject = originals[card] }));
            }

            if (ZoneServiceRegistry.Get(player) is not { } zones)
            {
                ArrangeLibrary();
                ZoneService.MoveNonbattlefieldCards(moves);
            }
            else if (exiled is null)
                await zones.MoveCardsToAsync(moves, resolution, ArrangeLibrary).ConfigureAwait(false);
            else
            {
                // CR 400.7, 406.3, 614.6. Only the committed face-up exile of the allocated object grants play.
                var moved = await zones.MoveCardsReportingAsync(moves, resolution, ArrangeLibrary).ConfigureAwait(false);
                if (StillPlaying() && exiled is { Zone: ZoneType.Exile, IsExiledFaceDown: false }
                    && moved.Any(move => move.From == ZoneType.Library && move.To == ZoneType.Exile
                        && move.Original == originals[exiled] && move.Result == exiled.Ref))
                    ExilePlayPermission.GrantUntil(exiled, player, PermittedCastPrice.ItsManaCost,
                        ExilePlayExpiry.EndOfTurn, ResolvingGame.EventBus(resolution, null));
            }

            bool StillPlaying() => player.IsInGame && (decisions is null || decisions.IsSeated(player));
            bool IsOriginal(ICard card) => StillLookedAt(looking, card, originals[card]);

            void ArrangeLibrary()
            {
                if (!StillPlaying()) return;
                top.RemoveAll(card => !IsOriginal(card));
                bottom.RemoveAll(card => !IsOriginal(card));
                ScryAction.Arrange(player, top, bottom);
                if (Remainder == LookRemainder.RandomBottom)
                    LibraryBottom.PutInRandomOrder(player, remaining.Where(IsOriginal), looking);
            }

            ValueTask<ICard?> ChooseAsync(LookDestination destination, IReadOnlyList<ICard> offered, bool canFillExile)
            {
                var bottomPick = destination == LookDestination.Bottom;
                var playable = canFillExile && resolution.Game is { } game
                    ? offered.Where(card => CastJudge.CanPlayAfterLook(game, player, card, looking)).ToArray()
                    : [];
                var distribution = bottomPick || playable.Length != 0 ? new LibraryDistributionPick(bottomPick, playable) : null;
                return ChooseLookedAtLibraryCard(context, offered, offered, Question(destination), mayDecline: false, distribution);
            }
        }

        private static string Question(LookDestination destination) => destination switch
        {
            LookDestination.Hand => "Choose a card to put into your hand",
            LookDestination.Graveyard => "Choose a card to put into your graveyard",
            LookDestination.Top => "Choose a card to put on top of your library",
            LookDestination.Bottom => "Choose a card to put on the bottom of your library",
            LookDestination.ExileForPlay => "Choose a card to exile and play this turn",
            _ => throw new ArgumentOutOfRangeException(nameof(destination)),
        };
    }
}
