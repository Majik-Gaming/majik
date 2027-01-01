using System.Collections;
using Majik.Core.Abilities;
using Majik.Core.Counters;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Decisions;
using Majik.Core.Game;
using Majik.Core.Layers;
using Majik.Core.Layers.Legacy;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.Zones;

namespace Majik.Core.Effects;

/// <summary>
/// CR 614.1c, 707.5 — "You may have this [permanent] enter as a copy of …"
/// (<see cref="EntersAsCopy"/>). As the permanent enters, its controller chooses
/// one of what the line names, or nothing, and it enters as that copy (CR 707.2)
/// with the line's exceptions (CR 707.9).
///
/// <para>The question is asked on every path that puts the card onto the
/// battlefield. Where no game is running nobody can be asked, and the first
/// candidate is taken.</para>
/// </summary>
public sealed class EntersAsCopyReplacement : ICopyEntryReplacement
{
    private readonly ICard _card;
    private readonly EntersAsCopy _line;
    private readonly ContinuousEffectsService _effects;
    private readonly ReplacementBus _bus;
    private readonly CopyEntryAbility _ability;

    /// <param name="origin">The printed name of the card whose text holds the line.</param>
    public EntersAsCopyReplacement(
        ICard card,
        EntersAsCopy line,
        ContinuousEffectsService effects,
        ReplacementBus bus,
        string origin)
    {
        _card = card ?? throw new ArgumentNullException(nameof(card));
        _line = line ?? throw new ArgumentNullException(nameof(line));
        _effects = effects ?? throw new ArgumentNullException(nameof(effects));
        _bus = bus ?? throw new ArgumentNullException(nameof(bus));
        _ability = new(card, origin ?? throw new ArgumentNullException(nameof(origin)));
    }

    CopyEntryAbility ICopyEntryReplacement.Ability => _ability;

    /// <summary>The line as read from the card.</summary>
    public EntersAsCopy Line => _line;

    public ICard EntryAbilitySource => _card;
    public bool OneShot => false;
    public ReplacementStep Step => ReplacementStep.EnterAsCopy;
    public object? Tag => this;

    /// <summary>#3929 — "you may have it enter as a copy": a player's choice.</summary>
    public bool RequiresChoice => true;

    public bool AsksOnEveryPath => true;

    public bool Applies(ZoneMoveIntent intent, IReadOnlyList<object> history) =>
        ReferenceEquals(intent.Card, _card)
        && intent.ToZone == ZoneType.Battlefield
        && intent.FromZone != ZoneType.Battlefield
        && (!_line.RequiresAttack || (intent.Controller ?? _card.Owner) is { } controller && _line.IsEnabled(controller));

    public ZoneMoveIntent? Replace(ZoneMoveIntent intent, IReadOnlyList<object> history)
    {
        if (!Offer(intent, out var target, out var controller, out var candidates)) return intent;

        ICard? chosen = candidates[0];
        // A move with no context to await through: the game asks and its thread
        // waits, as it does for an order of replacements (CR 616.1).
        _bus.AskNow?.Invoke(async ct =>
        {
            chosen = await PlayerDecisions.Of(controller)
                .Ask(Question(controller, candidates, intent.CastX ?? 0, view: null), ct).ConfigureAwait(false);
            return true;
        });
        return Enter(intent, target, chosen as Permanent);
    }

    public async ValueTask<ZoneMoveIntent?> ReplaceAsync(
        ZoneMoveIntent intent, IReadOnlyList<object> history, ResolutionContext ctx)
    {
        if (!Offer(intent, out var target, out var controller, out var candidates)) return intent;

        var chosen = await (ctx.DecisionsOf(controller) ?? ctx.Decisions)
            .Ask(Question(controller, candidates, intent.CastX ?? 0, ctx.Game), ctx.Ct).ConfigureAwait(false);
        return Enter(intent, target, chosen as Permanent);
    }

    private bool Offer(
        ZoneMoveIntent intent, out Permanent target, out Player controller, out IReadOnlyList<ICard> candidates)
    {
        target = (_card as Permanent)!;
        controller = (intent.Controller ?? _card.Owner)!;
        candidates = [];
        if (target is null || controller is null) return false;

        // CR 202.3, 601.2h. The paid mana includes mana spent on additional costs. A direct entry has no such payment.
        var spent = _line.Sources.AtMostManaSpent
            ? intent.WasCast && _card is Card cast ? cast.TotalManaSpentThisCast : 0
            : (int?)null;
        candidates = [.. _line.Sources.CandidatesFor(controller, _card, spent)];
        return candidates.Count > 0; // no candidate → enters as printed.
    }

    private ChooseOne<ICard> Question(Player controller, IReadOnlyList<ICard> candidates, int castX, GameContext? view) =>
        new(
            controller,
            new DecisionContext(DecisionReason.FromPile, $"{_card.Name} — choose what to enter as a copy of")
            {
                View = view,
                SourceName = _card.Name,
                Chooser = controller,
                Intent = CopyActivationPolicy.EntryIntent(_line.Except),
            },
            _line.Except is { CountedSize: not null } or { SetTypeLine: not null } or { RemoveSupertypes.Length: > 0 }
                or { AddAbilities.Count: > 0 }
                || _line is { PlusOneCounterIfCreature: true } or { LoyaltyCounterIfPlaneswalker: true }
                    or { CounterIfOwnDonor: not null } or { CopyDonorCounters: true } or { EntryCounters.Count: > 0 }
                // A creature is weighed against its own body, a 0/0 included.
                || _card is Permanent body && CurrentCharacteristics.HasType(body, CardType.Creature)
                ? new ScoredChoices(candidates, (Permanent)_card, _line, castX) : new CopyChoices(candidates, (Permanent)_card),
            Optional: true)
        {
            // A seat that does not answer takes the first one rather than none.
            Suggested = candidates[0],
        };

    // The bot can read the entrant; a person answers the same optional card prompt.
    internal class CopyChoices(IReadOnlyList<ICard> cards, Permanent entrant) : IReadOnlyList<ICard>
    {
        public Permanent Entrant { get; } = entrant;

        public int Count => cards.Count;
        public ICard this[int index] => cards[index];
        public IEnumerator<ICard> GetEnumerator() => cards.GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    internal sealed class ScoredChoices(IReadOnlyList<ICard> cards, Permanent entrant, EntersAsCopy line, int castX)
        : CopyChoices(cards, entrant)
    {
        public EntersAsCopy Line { get; } = line;
        public int CastX { get; } = castX;
    }

    // TappedBefore: whether the permanent was entering tapped for another reason than this copy.
    internal sealed record EntryExtras(EntersAsCopy Line, IReadOnlySet<CardType> CopiedTypes, bool OwnDonor,
        IReadOnlyList<KeyValuePair<CounterType, int>> DonorCounters, bool TappedBefore)
    {
        internal ZoneMoveIntent Apply(ZoneMoveIntent entry)
        {
            // CR 614.12, 707.9f. Read the prospective entrant after its copy and other exceptions, including statics.
            entry = entry with { CopyEntryExtras = null };
            var result = entry;
            if (Line.PlusOneCounterIfCreature || Line.LoyaltyCounterIfPlaneswalker)
            {
                // Detached moves lack a board projection. Use the accepted copy's types in that case.
                var types = LegacyBoard.EntryCharacteristics(entry, CharacteristicSet.Types)?.Types ?? CopiedTypes;
                if (Line.PlusOneCounterIfCreature && types.Contains(CardType.Creature))
                    result = result.WithExtraCounter(CounterType.PlusOnePlusOne, 1);
                if (Line.LoyaltyCounterIfPlaneswalker && types.Contains(CardType.Planeswalker))
                    result = result.WithExtraCounter(CounterType.Loyalty, 1);
            }
            if (OwnDonor && Line.CounterIfOwnDonor is { } own)
                result = result.WithExtraCounter(own, 1);
            foreach (var (counter, amount) in DonorCounters)
                result = result.WithExtraCounter(counter, amount);
            if (entry.Card is not Permanent entrant || EntryCounters.EnteringController(entry, entrant) is not { } controller)
                return result;
            foreach (var rider in Line.EntryCounters)
            {
                if (!rider.Matches(entry)) continue;
                var amount = rider.Amount.OnEntry(entry, entrant, controller);
                result = result.WithExtraCounter(rider.Counter, amount);
            }
            return result;
        }
    }

    private ZoneMoveIntent Enter(ZoneMoveIntent intent, Permanent target, Permanent? source)
    {
        if (source is null) return intent; // declined.

        // CR 707.2, 707.9b — the entrant gets the source's copiable values and the printed
        // exceptions. A later copy takes those values independently of this effect's duration.
        var copy = CopyEffects.RegisterCopy(
            _effects,
            target,
            source,
            expiresAtEndOfTurn: _line.UntilEndOfTurn,
            // The entering permanent (CR 707.9, 400.7).
            tracking: ObjectTracking.NextBattlefieldObject,
            except: _line.Except);
        var gifts = copy.Copy!;
        gifts.EntryCopyChoice = source.Ref.CardId;

        // Plumb the layer service into the card so P/T / type / subtype reads
        // consult the copied characteristics (CR 613).
        target.ActiveEffects = _effects;

        // CR 707.9e. An entry rider belongs to the accepted copy. A later accepted copy supersedes it.
        if (!_line.HasEntryExtras && intent.CopyEntryExtras is null) return intent;
        var tapped = intent.CopyEntryExtras?.TappedBefore ?? intent.EntersTapped;
        return intent with
        {
            // CR 616.1c, 616.1e. "Enters tapped" is part of the event the other replacements then see and may change.
            EntersTapped = tapped || _line.EntersTapped,
            CopyEntryExtras = _line.HasEntryExtras
                ? new(_line, gifts.ActiveValues!.Spec.Values.Types,
                    ReferenceEquals(intent.Controller ?? target.Owner, source.Controller),
                    _line.CopyDonorCounters ? [.. source.Counters.All] : [], tapped)
                : null,
        };
    }
}
