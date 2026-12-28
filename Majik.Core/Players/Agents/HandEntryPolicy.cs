using System.Collections;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Mana;
using Majik.Core.Services;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;

namespace Majik.Core.Players.Agents;

/// <summary>The one bot policy for "you may put a card, or up to that many cards, from your hand onto the battlefield" (and
/// for imprinting one), shared by both bot agents: take as many as allowed, the most valuable first
/// (<see cref="SacrificeTradePolicy.Value"/>), and none that would be wasted. It reads only the chooser's own hand and what
/// every player sees. A looked-at library card that would enter directly is judged the same way
/// (<see cref="Decisions.LibraryDistributionPick.ToBattlefield"/>).</summary>
public static class HandEntryPolicy
{
    /// <summary>Whether a pick of one card of a hand is for putting it in.</summary>
    public static bool Asks(BotIntent intent) => intent.HasAny(BotIntent.CheatIntoPlay);

    internal static IReadOnlyList<ICard> WithEntryPreview(IReadOnlyList<ICard> cards, EntryCounters.ConditionalEntryCounters? counters,
        bool untappedHaste = false, EntrantAtNextEndStep? delayed = null) =>
        delayed?.RemovesEntrant == true ? new TemporaryChoices(cards, counters, untappedHaste, delayed)
        : untappedHaste ? new HasteChoices(cards, counters)
        : counters is null ? cards : new EntryChoices(cards, counters);

    // Only the private choice carries its proposed benefits. Plain hand prompts keep their ordinary options.
    internal class EntryChoices(IReadOnlyList<ICard> cards, EntryCounters.ConditionalEntryCounters? counters) : IReadOnlyList<ICard>
    {
        internal EntryCounters.ConditionalEntryCounters? Counters { get; } = counters;
        public int Count => cards.Count;
        public ICard this[int index] => cards[index];
        public IEnumerator<ICard> GetEnumerator() => cards.GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    internal sealed class HasteChoices(IReadOnlyList<ICard> cards, EntryCounters.ConditionalEntryCounters? counters)
        : EntryChoices(cards, counters);

    internal sealed class TemporaryChoices(IReadOnlyList<ICard> cards, EntryCounters.ConditionalEntryCounters? counters,
        bool untappedHaste, EntrantAtNextEndStep delayed) : EntryChoices(cards, counters)
    {
        internal bool UntappedHaste { get; } = untappedHaste;
        internal EntrantAtNextEndStep Delayed { get; } = delayed;
    }

    /// <summary>The one card to put in: the most valuable worth it, the first of equals. When none is: null, or the most
    /// valuable where one must be chosen (CR 609.3).</summary>
    public static ICard? Best(IEnumerable<ICard> candidates, bool optional = true) =>
        Best(candidates, optional, counters: null);

    internal static ICard? Best(IEnumerable<ICard> candidates, bool optional, EntryCounters.ConditionalEntryCounters? counters,
        bool untappedHaste = false, EntrantAtNextEndStep? delayed = null)
    {
        var temporary = delayed?.RemovesEntrant == true;
        var sacrificed = delayed is EntrantAtNextEndStep.Sacrifice;
        ManaTypes? missing = null;
        bool? attack = null;
        ICard? best = null, bestFixingLand = null;
        // One that leaves again and gives less than it costs stays in the hand.
        var bestValue = temporary && optional ? -1 : int.MinValue;
        var bestFixingValue = int.MinValue;
        foreach (var card in candidates)
        {
            if (Score(card, counters) is not { } value) continue;
            if ((untappedHaste || temporary) && card is Permanent permanent && card.Owner is { } owner)
            {
                // The chooser's lands would cast it to stay: it is not given up for one turn.
                if (sacrificed && optional && LandsCouldCast(permanent, owner)) continue;
                // A temporary entrant is valued for its entry and what it can do before it leaves.
                value = temporary ? delayed!.LeavingValue(permanent) : value - SacrificeTradePolicy.CardValue(permanent);
                value += EntryReturnPolicy.ImmediateEntryValue(permanent, owner, includeDraws: temporary);
                if (sacrificed && owner.Game is { } game && game.CurrentStep?.IsMain() == true
                    && ReferenceEquals(game.Services.Effects.ActivePlayer, owner) && permanent.PrintedLoyalty is { } loyalty
                    && permanent.Abilities.OfType<LoyaltyAbility>().Any(ability => ability.LoyaltyChange >= -loyalty))
                    value += 2 * loyalty;
                if (untappedHaste || sacrificed && permanent.HasEffectiveKeyword("Haste"))
                {
                    attack ??= HasAnOpenAttack(owner);
                    if (permanent.IsEffectivelyCreature() && !permanent.HasEffectiveKeyword("Defender") && attack.Value)
                        value += 3 * Math.Max(0, permanent.GetEffectivePower());
                    // One use of its mana does not pay for a permanent that is sacrificed.
                    if (!sacrificed && permanent.Abilities.OfType<IManaAbility>().Any())
                        value += 2;
                }
            }
            if (value > bestValue) (best, bestValue) = (card, value);
            if (card is not { Zone: ZoneType.Hand, Owner: { } chooser }
                || !CurrentCharacteristics.HasType(card, CardType.Land)) continue;

            missing ??= ManaTypes.Colors & ~ManaCouldProduce.Of(chooser, ReflectedLands.YouControl, colorsOnly: true);
            if (value > bestFixingValue && AddsColor(card, missing.Value))
                (bestFixingLand, bestFixingValue) = (card, value);
        }
        if (bestFixingLand is not null && best is not null && CurrentCharacteristics.HasType(best, CardType.Land))
            return bestFixingLand;
        return best ?? (optional ? null : candidates.MaxBy(card => SacrificeTradePolicy.Value(card)));
    }

    // Every land counts, tapped or not, so the answer is the same before and after the activation is paid for.
    private static bool LandsCouldCast(Permanent card, Player chooser)
    {
        var cost = ManaCost.Parse(card.ManaCost ?? "");
        return chooser.Zones.Battlefield.CardsView.Count(static land => CurrentCharacteristics.HasType(land, CardType.Land)) >= cost.CheapestTotal
            && (ManaCouldProduce.TypesOf(cost) & ManaTypes.Colors
                & ~ManaCouldProduce.Of(chooser, ReflectedLands.YouControl, colorsOnly: true)) == ManaTypes.None;
    }

    private static bool HasAnOpenAttack(Player owner) =>
        owner.Game is { } game && ReferenceEquals(game.Services.Effects.ActivePlayer, owner)
        && game.CurrentStep is < StepStateType.DeclareAttackers
        && game.Players.Any(player => !ReferenceEquals(player, owner) && player.IsInGame
            && !player.Zones.Battlefield.CardsView.Any(card =>
                card is Permanent { IsPresentOnBattlefield: true, IsTapped: false } blocker && blocker.IsEffectivelyCreature()));

    private static bool AddsColor(ICard card, ManaTypes missing)
    {
        if (missing == ManaTypes.None) return false;
        foreach (var ability in card.Abilities)
            if (ability is IManaAbility mana && (ManaCouldProduce.TypesOf(mana.ManaGenerated) & missing) != 0) return true;
        return false;
    }

    private static IEnumerable<ICard> BestFirst(IEnumerable<ICard> candidates) =>
        candidates.Where(Worth).OrderByDescending(card => SacrificeTradePolicy.Value(card));

    internal static IReadOnlyList<ICard> BestWithCounters(IReadOnlyList<ICard> candidates, int max,
        EntryCounters.ConditionalEntryCounters counters) => candidates.Select(card => (Card: card, Value: Score(card, counters)))
        .Where(candidate => candidate.Value is not null).OrderByDescending(candidate => candidate.Value)
        .Take(max).Select(candidate => candidate.Card).ToList();

    private static int? Score(ICard card, EntryCounters.ConditionalEntryCounters? counters)
    {
        if (counters is null || card is not Permanent permanent || card.Owner is not { } owner)
            return Worth(card) ? SacrificeTradePolicy.Value(card) : null;

        // The chooser can see this card and the battlefield. The estimate applies the offered riders without moving
        // anything or taking an as-entry choice, and counts what the board's counter replacements would leave of them.
        var entry = EntryCounters.Preview(counters.AddTo(new ZoneMoveIntent(card, ZoneType.Hand, ZoneType.Battlefield, owner)));
        var growth = entry.PlusOneCountersOnEnter;
        if (CastJudge.WastedAtZero(card) && permanent.GetEffectiveToughness() + growth <= 0) return null;
        if (owner.Game is { } game && !EntryReturnPolicy.WorthEntry(card, owner, game.Players)) return null;
        var charge = entry.CountersOnEnter.GetValueOrDefault(CounterType.Charge);
        return SacrificeTradePolicy.Value(card) + growth * 2 + StationPolicy.EntryChargeValue(permanent, charge);
    }

    /// <summary>Whether putting <paramref name="card"/> in, or imprinting it, buys anything. CR 107.3b: its X is 0, so a
    /// creature with no toughness of its own dies and a spell is copied for nothing. Nor one whose entry could only hit
    /// its owner's side (<see cref="EntryReturnPolicy"/>).</summary>
    internal static bool Worth(ICard card) =>
        !CastJudge.WastedAtZero(card)
        && !(ManaCost.Parse(card.ManaCost ?? "").HasX
            && (CurrentCharacteristics.HasType(card, CardType.Instant) || CurrentCharacteristics.HasType(card, CardType.Sorcery)))
        && (card.Owner is not { Game: { } game } owner || EntryReturnPolicy.WorthEntry(card, owner, game.Players));

    /// <summary>Answer a pick of several of the chooser's own hand cards to put onto the battlefield
    /// (<see cref="BotIntent.CheatIntoPlay"/>). Returns false for any other request.</summary>
    public static bool TryChoose(ChoiceRequest request, out IReadOnlyList<object> answer)
    {
        ArgumentNullException.ThrowIfNull(request);
        var candidates = request.Candidates ?? Array.Empty<object>();
        if (request.Kind != ChoiceKind.PickN || !Asks(request.Intent)
            || request.Chooser is not { } chooser || candidates.Count == 0
            || !candidates.All(c => c is ICard { Zone: ZoneType.Hand } card && card.Owner == chooser))
        {
            answer = Array.Empty<object>();
            return false;
        }

        answer = BestFirst(candidates.Cast<ICard>())
            .Take(request.Max)
            .Cast<object>().ToList();
        return true;
    }
}
