using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Players.Agents.BotPolicies;
using Majik.Core.Zones;
using Majik.Core.Keywords;
using Majik.Core.Payments;
using Majik.Core.Simulation;
using Majik.Core.Stack;
using Majik.Core.ValueObjects;

namespace Majik.Core.Players.Agents;

/// <summary>
/// The bots' one rule for a ward that asks for mana (CR 702.21a), and for "becomes the target ..., counter that spell or
/// ability" with or without a payment (CR 603.2, 118.12a). A spell or ability aimed at a permanent that gets it countered,
/// by a ward or a counter its controller can't or won't pay, is not aimed there while there is another target, and
/// <see cref="CastJudge.HasPayableAim(GameContext, ICard, SpellDefinition, IAlternativeCost?, IReadOnlyList{IAdditionalCost}?, int?)"/>
/// holds a harmful spell that reaches nothing else. The mana for the spell itself, and for wards already waiting to resolve
/// against the bot, is set aside first (CR 601.2h).
/// </summary>
public static class WardPricePolicy
{
    /// <summary>The request without the permanents whose ward would counter what is being announced, when that leaves enough
    /// of the others' to name.</summary>
    public static TargetRequest Constrain(GameContext game, TargetRequest request)
    {
        ArgumentNullException.ThrowIfNull(game);
        ArgumentNullException.ThrowIfNull(request);
        var self = game.Self;
        if (!AnyWarded(request.LegalCandidates, self) && !AnyCounters(game, opponentsOnly: false)) return request;

        var reachable = Reachable(game, request.LegalCandidates);
        // With only its own left the bot would harm itself instead, unless nothing but its own was dropped.
        return reachable.Count < request.LegalCandidates.Count && reachable.Count >= Math.Max(1, request.MinTargets)
            && (reachable.Count(candidate => !IsOwn(candidate, self)) >= Math.Max(1, request.MinTargets)
                || request.LegalCandidates.All(candidate => IsOwn(candidate, self) || reachable.Contains(candidate)))
                ? request.WithCandidates(reachable) with { CandidatesSynthesized = request.CandidatesSynthesized }
                : request;
    }

    /// <summary>The candidates whose ward would not counter what is being announced, or all of them when it would for each.
    /// For an aim that harms none of them, so the bot's own count as well as the others'.</summary>
    internal static IReadOnlyList<object> WithinReach(GameContext game, IReadOnlyList<object> candidates) =>
        (AnyWarded(candidates, game.Self) || AnyCounters(game, opponentsOnly: false))
            && Reachable(game, candidates) is { Count: > 0 } reachable ? reachable : candidates;

    private static List<object> Reachable(GameContext game, IReadOnlyList<object> candidates)
    {
        var toll = game.Stack.LatestCastBy(game.Self) is { } cast
            ? Toll.ForCast(game, cast.Card, cast.Alternative, cast.Additional, withoutPayingManaCost: false)
            : Toll.ForAbility(game);
        return candidates.Where(candidate => !toll.IsOutOfReach(candidate)).ToList();
    }

    /// <summary>Whether an opponent has a permanent with a ward that asks for mana, or one that counters what aims.</summary>
    internal static bool IsOnTheTable(GameContext game)
    {
        foreach (var player in game.AllPlayers)
        {
            if (ReferenceEquals(player, game.Self)) continue;
            if (AnyWarded(player.Zones.Battlefield.CardsView, game.Self)) return true;
        }
        return AnyCounters(game, opponentsOnly: true);
    }

    // Asked of every cast a bot weighs, so it allocates nothing.
    private static bool AnyCounters(GameContext game, bool opponentsOnly)
    {
        var players = game.AllPlayers;
        for (var p = 0; p < players.Count; p++)
        {
            if (opponentsOnly && ReferenceEquals(players[p], game.Self)) continue;
            var battlefield = players[p].Zones.Battlefield.CardsView;
            for (var c = 0; c < battlefield.Count; c++)
            {
                if (battlefield[c] is not Permanent permanent) continue;
                var abilities = permanent.Abilities;
                for (var a = 0; a < abilities.Count; a++)
                    if (Counter(abilities[a]) is not null) return true;
            }
        }
        return false;
    }

    // "Becomes the target ..., counter that spell or ability [unless its controller pays {N}]", 0 for no payment. Unlike a
    // ward it may watch permanents other than its own, and counters its controller's aim unless it says whose (CR 603.2).
    private static (TriggerDef.BecomesTarget When, int Pays)? Counter(IAbility ability) => ability is TriggeredAbility
    {
        Definition:
        {
            If: null, When: TriggerDef.BecomesTarget when,
            Effect: EffectDef.CounterTriggeringCast { TargetingSpell: true, OrAbility: true } counter,
        },
    } ? (when, counter.UnlessControllerPays) : null;

    // Asked of every cast a bot weighs, so it allocates nothing.
    private static bool AnyWarded(IReadOnlyList<object> candidates, Player self)
    {
        for (var i = 0; i < candidates.Count; i++)
        {
            if (OpposingPermanent(candidates[i], self) is not { } permanent) continue;
            var abilities = permanent.Abilities;
            for (var j = 0; j < abilities.Count; j++)
                if (Price(abilities[j]) is not null || AsksForDiscard(abilities[j])) return true;
        }
        return false;
    }

    private static Permanent? OpposingPermanent(object candidate, Player self) =>
        candidate is Permanent { Controller: { } controller } permanent && !ReferenceEquals(controller, self)
            && self.Game?.AreOpponents(self.Id, controller.Id) != false ? permanent : null;

    private static ManaCost? Price(IAbility ability) => ability is TriggeredAbility
        { Program: TriggerProgram.WardProgram { Payment: WardTriggerWiring.WardPayment.Mana, Mana: { } price } } ? price : null;

    private static bool AsksForDiscard(IAbility ability) => ability is TriggeredAbility
    {
        Definition:
        {
            When: TriggerDef.BecomesTarget { Who: TriggerPlayer.AnOpponent, PrintedReference: not null, SpellOnly: true },
            Effect: EffectDef.CounterTriggeringCast { TargetingSpell: true, UnlessControllerDiscards: true },
        },
    };

    /// <summary>Whether a cast leaves the mana for the wards waiting to resolve against the bot's own spells and abilities.</summary>
    internal static bool LeavesWhatIsOwed(GameContext game, ICard card, IAlternativeCost? alternative,
        IReadOnlyList<IAdditionalCost>? additional, bool withoutPayingManaCost)
    {
        if (Owed(game) is not { IsZero: false } owed) return true;
        var mana = ManaOf(game.Self);
        alternative = FreeAlternative(alternative, withoutPayingManaCost);
        var printed = game.SpellDefinitions?.Invoke(card, game.Self)?.AdditionalCostsOrEmpty;
        var costs = printed is { Count: > 0 } ? printed.Union(additional ?? []).ToArray() : additional;
        return !CanPay(mana, owed) || CanPay(mana, owed.Combine(PriceOf(game, card, alternative, ForecastCosts(game, card, alternative, costs))));
    }

    // CR 605.3a: a ward is paid with any source the bot would activate, a Treasure among them, so auto-pay's answer is too narrow.
    private static ManaAvailability ManaOf(Player self) => new(PaymentContext.For(self), BotManaPolicy.MayTapOrSpend);

    private static bool CanPay(ManaAvailability mana, ManaCost cost) =>
        mana.CanPayWithAnySource(cost, Mana.ManaSpendContext.None) == ManaAffordability.Payable;

    // What a ward or a counter's payment asks once its trigger waits on the stack.
    private static ManaCost? Asked(IAbility ability) =>
        Price(ability) ?? (Counter(ability) is { Pays: > 0 } counter ? ManaCost.Zero.AddGenericCost(counter.Pays) : null);

    // The mana of the ward triggers on the stack that name something of the bot's worth keeping.
    private static ManaCost Owed(GameContext game)
    {
        var owed = ManaCost.Zero;
        if (game.Stack.IsEmpty) return owed;
        foreach (var entry in game.Stack.GetAll())
            if (StackEntry.Unwrap(entry) is TriggeredAbility { Firing.TargetingEntry: { } named } ward && Asked(ward) is { } price
                && ReferenceEquals(named.Controller, game.Self) && game.Stack.Contains(named) && TargetPoolDefaults.IsCounterable(named)
                && PaymentOfferPolicy.KeepsFromCounter(price.CheapestTotal, (named as Spells.ISpell)?.Card))
                owed = owed.Combine(price);
        return owed;
    }

    private static ManaCost PriceOf(GameContext game, ICard card, IAlternativeCost? alternative, IReadOnlyList<IAdditionalCost>? additional) =>
        CostReduction.TotalCost(card, game.Self, game.AllPlayers, alternative, additional, activePlayer: game.ActivePlayer);

    private static IReadOnlyList<IAdditionalCost>? ForecastCosts(GameContext game, ICard card, IAlternativeCost? alternative,
        IReadOnlyList<IAdditionalCost>? costs) =>
        costs?.Any(cost => cost is OneOfAdditionalCost) == true
            ? costs.Select(cost => PriceBranchValue.Payment(game, card, alternative, cost)).OfType<IAdditionalCost>().ToArray()
            : costs;

    private static IAlternativeCost? FreeAlternative(IAlternativeCost? alternative, bool withoutPayingManaCost) =>
        withoutPayingManaCost && alternative is null ? new CastFromExileAlternativeCost("without paying its mana cost", ManaCost.Zero) : alternative;

    private static bool IsOwn(object candidate, Player self) => candidate switch
    {
        Player player => ReferenceEquals(player, self),
        ICard card => ReferenceEquals(card.Controller ?? card.Owner, self),
        _ => false,
    };

    /// <summary>What a bot can and will pay a ward with, beside the cost of what it announces.</summary>
    internal sealed class Toll
    {
        private readonly GameContext _game;
        private readonly Player _self;
        private readonly ICard? _spell;
        private readonly ManaCost _reserved;
        private readonly bool _uncounterable;
        private readonly int _spareCards;
        private ManaAvailability? _mana;

        private Toll(GameContext game, ICard? spell, ManaCost reserved, bool uncounterable, int spareCards = 0) =>
            (_game, _self, _spell, _reserved, _uncounterable, _spareCards) =
                (game, game.Self, spell, reserved, uncounterable, spareCards);

        internal static Toll ForAbility(GameContext game) => new(game, null, Owed(game), uncounterable: false);

        internal static Toll ForCast(GameContext game, ICard card, IAlternativeCost? alternative,
            IReadOnlyList<IAdditionalCost>? additional, bool withoutPayingManaCost)
        {
            alternative = FreeAlternative(alternative, withoutPayingManaCost);
            var costs = ForecastCosts(game, card, alternative, additional);
            return new(game, card, Owed(game).Combine(PriceOf(game, card, alternative, costs)),
                card is Card { PendingCastUncounterable: true }
                    || card.Abilities.OfType<KeywordAbility>().Any(KeywordMarkers.IsUncounterable),
                SpareCards(game, card, costs));
        }

        private static int SpareCards(GameContext game, ICard card, IReadOnlyList<IAdditionalCost>? additional)
        {
            var spare = game.Self.Zones.Hand.Count - (card.Zone == ZoneType.Hand ? 1 : 0);
            if (additional is not null)
                foreach (var price in additional)
                    if (price is IChooseCardToDiscardCost single)
                    {
                        if (single.EligibleDiscards(game.Self).Count > 0) spare--;
                    }
                    else if (price is DiscardCardsAdditionalCost many) spare -= many.Count;
            if (spare <= 0 || game.Stack.IsEmpty) return spare;
            foreach (var entry in game.Stack.GetAll())
                if (StackEntry.Unwrap(entry) is TriggeredAbility { Firing.TargetingEntry: Spells.ISpell named } trigger
                    && ReferenceEquals(named.Controller, game.Self) && game.Stack.Contains(named)
                    && TargetPoolDefaults.IsCounterable(named) && AsksForDiscard(trigger)) spare--;
            return spare;
        }

        internal bool IsOutOfReach(object candidate)
        {
            if (_uncounterable || candidate is not Permanent { IsPresentOnBattlefield: true } aimed) return false;
            var needed = _reserved;
            var warded = false;
            if (OpposingPermanent(aimed, _self) is { } permanent)
            {
                var spare = _spareCards;
                foreach (var ability in permanent.Abilities)
                {
                    if (_spell is not null && AsksForDiscard(ability) && --spare < 0) return true;
                    if (Price(ability) is not { } price) continue;
                    if (!PaymentOfferPolicy.KeepsFromCounter(price.CheapestTotal, _spell)) return true;
                    needed = needed.Combine(price);
                    warded = true;
                }
            }
            return Countered(aimed, ref needed, ref warded) || warded && !CanPay(_mana ??= ManaOf(_self), needed);
        }

        // CR 603.2: each watcher that would counter this aim, its payments added to what the aim needs.
        private bool Countered(Permanent aimed, ref ManaCost needed, ref bool warded)
        {
            var players = _game.AllPlayers;
            for (var p = 0; p < players.Count; p++)
            {
                var battlefield = players[p].Zones.Battlefield.CardsView;
                for (var c = 0; c < battlefield.Count; c++)
                {
                    if (battlefield[c] is not Permanent { IsPresentOnBattlefield: true, Controller: { } controller } watcher)
                        continue;
                    var abilities = watcher.Abilities;
                    for (var a = 0; a < abilities.Count; a++)
                    {
                        if (Counter(abilities[a]) is not { } found
                            || !PermanentsBecomeTargetsCondition.WouldTake(found.When, _self, _spell, watcher, aimed, controller,
                                _game.TurnNumber))
                            continue;
                        if (found.Pays == 0 || !PaymentOfferPolicy.KeepsFromCounter(found.Pays, _spell)) return true;
                        needed = needed.Combine(ManaCost.Zero.AddGenericCost(found.Pays));
                        warded = true;
                    }
                }
            }
            return false;
        }
    }
}
