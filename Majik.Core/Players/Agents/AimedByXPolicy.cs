using System.Collections.Immutable;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Game.Casting;
using Majik.Core.Payments;
using Majik.Core.Players.Agents.BotPolicies;
using Majik.Core.Stack;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;

namespace Majik.Core.Players.Agents;

/// <summary>CR 601.2b-c: the bots' X and target decisions use the same payable announcement and typed target filter.</summary>
public static class AimedByXPolicy
{
    public static bool Applies(SpellDefinition definition)
    {
        if (!definition.HasVariableX) return false;
        foreach (var request in definition.TargetRequests)
            if (request.ReadsAnnouncedX) return true;
        return false;
    }

    /// <summary>A payable X that reaches worthwhile targets, including when the mode has yet to be chosen.</summary>
    public static int? ChooseX(GameContext game, ICard card, SpellDefinition definition,
        IAlternativeCost? alternative = null, IReadOnlyList<IAdditionalCost>? offered = null, int? fixedX = null)
    {
        var cast = CurrentCast(game, card);
        definition = cast?.Definition ?? definition;
        if (definition.Modes.Count == 0)
        {
            var requests = definition.TargetRequests;
            if (requests is [var comparisonSlot] && ComparisonCastX.Applies(definition))
            {
                // The effect has already offered the cast at its own price (CR 107.3b, 608.2g).
                if ((fixedX ?? cast?.FixedX) is { } announced)
                    return Fits(game, card, requests, definition.Effect, announced) ? announced : null;

                var caster = game.Self;
                var proposal = new CastProposal
                {
                    Card = card, Caster = caster, Definition = definition,
                    Alternative = alternative ?? cast?.Alternative,
                    Additional = (cast?.Additional ?? [.. definition.AdditionalCostsOrEmpty, .. (offered ?? [])]).ToImmutableList(),
                };
                var mana = new ManaAvailability(PaymentContext.For(caster), BotManaPolicy.MayTapOrSpend);
                var effect = TargetEffect.OfSlot(definition.Effect, 0) ?? TargetEffect.OfSpell(card, comparisonSlot, 0, 1);
                var instruction = ComparisonCastX.CountsX(comparisonSlot)
                    ? TargetEffect.InstructionOf(definition.Effect, comparisonSlot, 0).Effect : definition.Effect;
                var values = ComparisonCastX.Payable(proposal, new CastDryContext(game, mana, null),
                    worthwhile: target => Worthwhile(target, comparisonSlot, effect, instruction, game), forBot: true);
                // With no target worth the mana the card waits for one: what else it does at X = 0 is not worth a card.
                if (values.IsEmpty) return null;
                return Best(comparisonSlot, values[^1],
                    takesControl: BorrowedCreaturePolicy.ControlOf(definition.Effect)?.TargetSlot == 0);
            }
            return FindX(game, card, definition, alternative, offered, fixedX,
                x => Fits(game, card, requests, definition.Effect, x));
        }
        if (cast?.Modes is { Count: > 0 } chosen)
            return FindX(game, card, definition, alternative, offered, fixedX,
                x => chosen.All(mode => FitsMode(game, card, definition, mode, x)));

        return FindX(game, card, definition, alternative, offered, fixedX, x =>
            Enumerable.Range(0, definition.Modes.Count).Count(mode => FitsMode(game, card, definition, mode, x))
                >= Math.Max(1, definition.MinModes));
    }

    /// <summary>From the modes the engine offers, keep a set with enough choices for one payable X and report that X.</summary>
    public static (IReadOnlyList<int> Offered, int? X) ForecastModes(
        GameContext game, IReadOnlyList<string> labels, IReadOnlyList<int> offered, int count)
    {
        var cast = game.Stack.BeingCast.LastOrDefault(c => ReferenceEquals(c.Caster, game.Self));
        return cast?.Definition is { } definition && definition.Modes.SequenceEqual(labels)
            ? ForecastModes(game, cast.Card, definition, offered, count, cast.Alternative)
            : (offered, null);
    }

    internal static (IReadOnlyList<int> Offered, int? X) ForecastModes(GameContext game, ICard card,
        SpellDefinition definition, IReadOnlyList<int> offered, int count, IAlternativeCost? alternative = null,
        IReadOnlyList<IAdditionalCost>? additional = null, int? fixedX = null)
    {
        if (ShieldAndLifeX.Applies(definition))
            return (offered, ShieldAndLifeX.Largest(game, card, definition, alternative, additional, fixedX));
        if (!Applies(definition)) return (offered,
            AnnouncedTokenPolicy.ChooseX(game, card, definition, alternative, additional, fixedX));

        var bounded = offered.Where(mode => RequestsFor(definition, mode).Any(request => request.ReadsAnnouncedX)).ToHashSet();
        if (bounded.Count == 0) return (offered, null);
        var picks = new List<int>(offered.Count);
        var found = FindX(game, card, definition, alternative, additional, fixedX, x =>
        {
            picks.Clear();
            foreach (var mode in offered)
                if (FitsMode(game, card, definition, mode, x)) picks.Add(mode);
            return picks.Count >= Math.Max(1, count) && picks.Any(bounded.Contains);
        });
        if (found.HasValue) return (picks, found);
        var others = offered.Where(mode => !bounded.Contains(mode)).ToArray();
        return (others.Length >= Math.Max(1, count) ? others : offered, null);
    }

    /// <summary>Rank only worthwhile members of the engine's target pool: for the X that has been announced, or to copy.</summary>
    public static TargetRequest Constrain(GameContext game, TargetRequest request)
    {
        if (request.CopyRetarget is not null || !request.ReadsAnnouncedX
            && SpellCopyPolicy.Of(request.Effect, request.RequirementIndex) is null) return request;
        var cast = game.Stack.BeingCast.LastOrDefault(c => ReferenceEquals(c.Caster, game.Self));
        if (cast is null && !ComparisonCastX.CountsX(request)) return request;
        var effect = TargetEffect.OfRequest(game, game.Self, request);
        var (instruction, _) = TargetEffect.InstructionOf(
            request.Effect ?? cast?.Definition?.Effect, request, request.RequirementIndex);
        var worthy = request.LegalCandidates.Where(target => Worthwhile(target, request, effect, instruction, game)).ToList();
        // An exact-X removal can reverse if the board changes after X was chosen (CR 734.1).
        return (request.CountIsX || worthy.Count >= request.MinTargets ? request.WithCandidates(worthy) : request)
            with { CandidatesSynthesized = false };
    }

    /// <summary>The X of the last range that can be paid and has a worthwhile target: as many targets as that, or the least
    /// mana that reaches the strongest of them. A new control keeps the largest X, whose whole group the target rule ranks.</summary>
    internal static int Best(TargetRequest request, TargetXOptions.Range last, bool takesControl = false) =>
        ComparisonCastX.CountsX(request) || takesControl || request.XComparison is { AtLeast: true } ? last.Max : last.Min;

    private static CastInProgress? CurrentCast(GameContext game, ICard card) => game.Stack.BeingCast.LastOrDefault(
        c => ReferenceEquals(c.Card, card) && ReferenceEquals(c.Caster, game.Self));

    internal static int? FindX(GameContext game, ICard card, SpellDefinition definition,
        IAlternativeCost? alternative, IReadOnlyList<IAdditionalCost>? offered, int? fixedX, Func<int, bool> fits,
        int highest = int.MaxValue, int? startingAt = null)
    {
        var caster = game.Self;
        var cast = CurrentCast(game, card);
        alternative ??= cast?.Alternative;
        if ((fixedX ?? cast?.FixedX) is { } setByEffect)
            return fits(setByEffect) ? setByEffect : null;

        var costs = cast?.Additional ?? [.. definition.AdditionalCostsOrEmpty, .. (offered ?? [])];
        var proposal = new CastProposal
        {
            Card = card, Caster = caster, Definition = definition, Alternative = alternative,
            Additional = costs.ToImmutableList(),
        };
        var payment = PaymentContext.For(caster);
        var mana = new ManaAvailability(payment, BotManaPolicy.MayTapOrSpend);
        var dry = new CastDryContext(game, mana, null);
        try
        {
            var considerReserve = AnnouncedTokenPolicy.MakesTokens(definition.Effect);
            ManaCost? reserve = null;
            var paidWithoutMana = 0;

            bool Payable(int x)
            {
                if (!fits(x) || !CostReduction.IsXAllowed(card, caster, x, alternative)) return false;
                // Once the reserve is known it settles most amounts, for less work than a search of the whole payment.
                if (x > 0 && reserve is not null && !LeavesTheReserve(x)) return false;
                if (!ActivateManaAbilities.CanPayOption(proposal with { X = x }, dry)) return false;
                if (x == 0 || !considerReserve) return true;
                considerReserve = false;
                reserve = CastJudge.SquadFollowUp(proposal, dry, payment, excludeVariableMana: true);
                if (reserve is null) return true;
                // CR 702.51a, 702.66a, 702.126a: what costs the bot nothing to tap or exile pays for part of X beside its mana.
                paidWithoutMana = TotalCostPayments.KindsOn(card, caster)
                    .SelectMany(kind => kind.Candidates(card, caster).Where(kind.IsFree)).Distinct().Count();
                return LeavesTheReserve(x);
            }

            bool LeavesTheReserve(int x)
            {
                var cost = DetermineTotalCost.Cheapest(proposal with { X = x }, dry).Match;
                return CastJudge.CanFundBoth(payment.Search, caster,
                    cost.WithGeneric(Math.Max(0, cost.Generic - paidWithoutMana)), reserve!);
            }

            var price = CostReduction.TotalCost(card, caster, game.AllPlayers, alternative, costs, activePlayer: game.ActivePlayer);
            if (!SpellX.IsAnnounced(definition, price))
            {
                var fixedByCost = SpellX.Unannounced(definition, card, alternative) ?? 0;
                return Payable(fixedByCost) ? fixedByCost : null;
            }

            if (price.HasX && Assist.Has(card))
            {
                var limit = Math.Min(highest, game.SuggestedActivationX ?? int.MaxValue);
                if (costs.Any(cost => cost is IVariableXAdditionalCost)) limit = Math.Min(limit, Math.Max(0, caster.LifeTotal - 1));
                SharedPaymentX.TryLargest(card, caster, game, definition, alternative, costs, out var shared,
                    limit, forBot: true, fits: x => fits(x) && LifeLossRule.CapX(game, caster, card, definition, x) == x);
                return shared;
            }

            var most = mana.Potential + costs.OfType<IReducesTotalCost>().Sum(cost => Math.Max(0, cost.ReductionAmount));
            if (TotalCostPayments.KindsOn(card, caster).Count > 0)
                most += caster.Zones.Battlefield.Count + caster.Zones.Graveyard.Count;
            // CR 601.2f: a cost reduction pays for that much more X.
            while (definition.XInManaCost && most < highest && CostReduction.TotalCost(card, caster, game.AllPlayers, alternative, costs,
                       xValue: most + 1, activePlayer: game.ActivePlayer).CheapestTotal <= mana.Potential) most++;
            if (!definition.XInManaCost) most = Math.Max(0, caster.LifeTotal - 1);
            else if (costs.Any(cost => cost is IVariableXAdditionalCost))
                most = Math.Min(most, Math.Max(0, caster.LifeTotal - 1));
            most = LifeLossRule.CapX(game, caster, card, definition, Math.Min(most, game.SuggestedActivationX ?? most));
            // A shield needs the first legal, payable amount that saves its recipient (CR 601.2e).
            // A mana-value restriction can rule out the exact amount without ruling out the next one.
            var upper = Math.Min(most, highest);
            if (startingAt is int least)
            {
                for (var x = least; x <= upper; x++)
                    if (Payable(x)) return x;
            }
            else
            {
                for (var x = upper; x >= 0; x--)
                    if (Payable(x)) return x;
            }
        }
        catch (InvalidOperationException)
        {
            // The price cannot be read for this announcement.
        }
        return null;
    }

    private static IEnumerable<TargetRequest> RequestsFor(SpellDefinition definition, int mode) =>
        ModalTargetLayout.ChosenRequirements(definition.Modes.Count, definition.TargetRequests, [mode]).Requests
            .OfType<TargetRequest>();

    private static bool FitsMode(GameContext game, ICard card, SpellDefinition definition, int mode, int x) =>
        Fits(game, card, RequestsFor(definition, mode).ToArray(),
            definition.Effect is EffectDef.Modal modal ? modal.Modes[mode].Effect : null, x);

    private static bool Fits(GameContext game, ICard card, IReadOnlyList<TargetRequest> requests, EffectDef? effect, int x)
    {
        var chooser = new TargetChooser(game.Self, card, SourceIsSpell: true, X: x);
        var foundBound = false;
        var foundTarget = false;
        var otherRequired = false;
        for (var slot = 0; slot < requests.Count; slot++)
        {
            var request = requests[slot];
            var minimum = request.CountIsX ? x : request.MinTargets;
            var bounded = request.ReadsAnnouncedX;
            if (!bounded && minimum == 0) continue;
            var spec = request.Spec;
            var candidates = TargetEvaluator.Candidates(spec, game, chooser);
            if (candidates.Count < minimum) return false;
            if (!bounded)
            {
                otherRequired = true;
                continue;
            }

            foundBound = true;
            var worthwhile = UsefulTargets(game, card, requests, effect, slot, candidates);
            if (worthwhile < minimum) return false;
            var maximum = request.CountIsX || request.MaximumQuantity == QuantityDef.AnnouncedX ? x : request.MaxTargets;
            foundTarget |= worthwhile > 0 && maximum > 0;
        }
        if (foundBound && !foundTarget && !otherRequired && !(x == 0 && PaysOffAtZero(effect, game))) return false;
        return !requests.Any(request => request.DistinctFromRequest.HasValue || request.ControlledByRequest.HasValue)
            || TargetFeasibility.HasLegalTargets(requests, game, card, sourceIsSpell: true, announcedX: x);
    }

    private static int UsefulTargets(GameContext game, ICard card, IReadOnlyList<TargetRequest> requests,
        EffectDef? effect, int slot, IReadOnlyList<object> candidates)
    {
        var request = requests[slot];
        var change = TargetEffect.OfSlot(effect, slot) ?? TargetEffect.OfSpell(card, request, slot, requests.Count);
        return candidates.Count(target => Worthwhile(target, request, change, effect, game));
    }

    private static bool PaysOffAtZero(EffectDef? effect, GameContext game) =>
        effect is EffectDef.Instructions sequence && sequence.Steps.Any(step => step is EffectDef.LibraryLook
            { Count: QuantityDef.Fixed { Value: > 0 } }) && game.Self.Zones.Library.Count > 0;

    internal static bool Worthwhile(object target, TargetRequest request, TargetEffect effect, EffectDef? instruction, GameContext game)
    {
        if (ComparisonCastX.CountsX(request) && target is Permanent permanentTarget)
        {
            if (instruction is EffectDef.Tap)
                return SingleTapActivation.Changes(game, permanentTarget) && CountedTapActivation.InTime(game, permanentTarget);
            if (instruction is EffectDef.RestrictCombat { Requirement: null } restrict
                && restrict.Restrictions.Contains(CombatRestriction.CannotBlock))
                return !permanentTarget.IsTapped && !ReferenceEquals(permanentTarget.Controller, game.Self)
                    && CountedTapActivation.InTime(game, permanentTarget);
            if (instruction is EffectDef.Untap)
                return CountedTapActivation.UntapPaysOff(game, permanentTarget);
        }
        if (SpellCopyPolicy.Of(instruction, request.RequirementIndex) is { } operation)
            return SpellCopyPolicy.Worthwhile(target, operation, game);
        if (effect.ExchangeWorth(target, game.Self) is { } exchange) return exchange > 0;
        if (instruction is EffectDef.PreventAllDamageThisTurn shield) return TurnDamageWorth.For(game, shield, null, target) > 0;
        if (effect.Borrowing is { } borrowing) return BorrowedCreaturePolicy.Worth(target, game.Self, borrowing) > 0;
        var owner = target switch
        {
            Player player => player,
            IStackObject spell => spell.Controller,
            ICard card => card.Controller ?? card.Owner,
            _ => null,
        };
        if (target is IStackObject waiting
            && (game.Stack.IsResolving(waiting) || effect.Counters && !TargetPoolDefaults.IsCounterable(waiting))) return false;
        if (effect.Destroys && target is Permanent permanent && ShieldCounter.SurvivesDestroy(permanent)) return false;

        var own = ReferenceEquals(owner, game.Self);
        // A graveyard return can bring another player's card under this caster's control (CR 110.2a).
        if (target is ICard { Zone: ZoneType.Graveyard } && instruction is EffectDef.ReturnFromGraveyard back)
            return GraveyardReturnPolicy.TargetValue(back, target, game.Self) > 0;
        return effect.Polarity switch
        {
            TargetPolarity.Harmful => !own,
            TargetPolarity.Beneficial => own,
            _ => !request.Intent.HasAny(BotIntent.Removal | BotIntent.Burn) || !own,
        };
    }
}
