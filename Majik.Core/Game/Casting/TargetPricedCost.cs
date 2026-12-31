using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Payments;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Targeting;

namespace Majik.Core.Game.Casting;

/// <summary>CR 601.2c before 601.2f. Quotes a cast with its target slots filled
/// temporarily, using the same total as the actual payment.</summary>
internal static class TargetPricedCost
{
    internal enum Kind { None, CountIncrease, Conditional }

    internal readonly record struct PriceTest(CostTargetPrice Rule, ICard Source, Player Controller)
    {
        internal bool Matches(object target) => Rule.Matches(target, Source, Controller);
    }

    internal static Kind For(ICard card, Player caster, GameContext game, out PriceTest? single, SpellFace? face = null)
    {
        using var readFace = card is Card concrete && face is not null ? concrete.ReadAsFace(face) : null;
        var kind = Kind.None;
        PriceTest? condition = null;
        var own = card.Abilities;
        for (var i = 0; i < own.Count; i++)
        {
            if (own[i] is CostReductionAbility { ReadsTargets: true }) Record(Kind.Conditional, null);
            if (own[i] is CostModifierAbility { Definition: { Lifetime: ModifierLifetime.ThisSpell, Targets: { } aims } rule })
                Record(aims.Beyond is null || rule.Operation == CostOperation.Reduce ? Kind.Conditional : Kind.CountIncrease,
                    aims.Beyond is null ? new(aims, card, caster) : null);
        }
        var players = game.AllPlayers;
        for (var seat = 0; seat < players.Count; seat++)
        {
            var board = players[seat].Zones.Battlefield.CardsView;
            for (var i = 0; i < board.Count; i++)
            {
                if (board[i] is not Permanent { IsPresentOnBattlefield: true } source) continue;
                var abilities = source.Abilities;
                for (var j = 0; j < abilities.Count; j++)
                {
                    if (abilities[j] is not CostModifierAbility { Definition: { Lifetime: ModifierLifetime.Battlefield, Targets: not null } rule }) continue;
                    IReadOnlySet<ValueObjects.ManaColor>? colors = null;
                    if (!rule.Applies(new(card, caster, source, game.ActivePlayer), ref colors)) continue;
                    Record(rule.Targets.Beyond is null || rule.Operation == CostOperation.Reduce ? Kind.Conditional : Kind.CountIncrease,
                        rule.Targets.Beyond is null ? new(rule.Targets, source, source.Controller ?? caster) : null);
                }
            }
        }
        single = condition;
        return kind;

        void Record(Kind next, PriceTest? test)
        {
            condition = kind == Kind.None ? test : null;
            if (next > kind) kind = next;
        }
    }

    internal static PriceTest? ForIndependentSlots(PriceTest? single, IReadOnlyList<TargetRequest?> requests) =>
        single is not null && requests.Count != 0 && requests.All(request => request is
        {
            MinTargets: 1, MaxTargets: 1, ReadsAnnouncedX: false, MaximumQuantity: null,
            DistinctFromRequest: null, ControlledByRequest: null,
        }) ? single : null;

    internal static TotalCost Quote(Card card, IReadOnlyList<IReadOnlyList<object>> targets, Func<TotalCost> read)
    {
        var before = card.PendingCastTargets;
        card.SetPendingCastTargets(targets);
        try
        {
            return read();
        }
        finally
        {
            if (before is null) card.ClearPendingCastTargets();
            else card.SetPendingCastTargets(before);
        }
    }

    internal static TotalCost Cheapest(CastProposal proposal, CastDryContext context, Func<TotalCost> read)
    {
        var (requests, _) = ModalTargetLayout.ChosenRequirements(proposal.Definition.Modes.Count,
            proposal.Definition.TargetRequests, proposal.Modes);
        if (requests.Count == 0 || proposal.Card is not Card card) return read();
        var kind = For(card, proposal.Caster, context.Game, out var single, context.Face);
        if (kind == Kind.None) return read();

        if (TargetSeatLayout.Bind(requests, context.Game, proposal.Caster) is { } seats)
            requests = seats.Expand(requests);
        TotalCost? best = null;
        var bestPayable = false;
        foreach (var price in Trials(proposal, context.Game, requests, [], read, ForIndependentSlots(single, requests)))
        {
            if (kind == Kind.CountIncrease && requests.Count == 1) return price;
            var payable = ActivateManaAbilities.CanPay(proposal, context, price);
            if (best is null || (payable && !bestPayable)
                || payable == bestPayable && price.Mana.CheapestTotal < best.Mana.CheapestTotal)
            {
                best = price;
                bestPayable = payable;
            }
        }
        return best ?? throw new InvalidOperationException($"Cannot cast {card.Name}: no legal targets (CR 601.2c).");
    }

    // First try the minimum, then each candidate in its own slot. Grow the
    // selected set when extra targets improve the quote (e.g. a cost reduction
    // per target), without enumerating subsets.
    internal static IEnumerable<TotalCost> Trials(CastProposal proposal, GameContext game,
        IReadOnlyList<TargetRequest?> requests, IReadOnlyList<IReadOnlyList<object>> fixedSlots, Func<TotalCost> read,
        PriceTest? independent = null)
    {
        var card = (Card)proposal.Card;
        var chooser = new TargetChooser(proposal.Caster, card, SourceIsSpell: true, X: proposal.X);
        if ((proposal.TargetCeilings ?? TargetCeilings.Bind(requests, game, chooser)) is { } ceilings)
            requests = ceilings.Apply(requests);
        var pools = new IReadOnlyList<object>[requests.Count];
        var slots = new IReadOnlyList<object>[requests.Count];
        var minima = new int[requests.Count];
        for (var i = 0; i < requests.Count; i++)
        {
            slots[i] = i < fixedSlots.Count ? fixedSlots[i] : [];
            var req = requests[i];
            if (i < fixedSlots.Count || req is null || req.MaxTargets == 0)
            {
                pools[i] = [];
                continue;
            }
            var spec = req.Spec;
            var live = TargetEvaluator.Candidates(spec, game, chooser);
            if (live.Count == 0 && req.ReadsItsPhrase && req.DistinctFromRequest is { } earlier && requests[earlier] is { } other)
                live = TargetEvaluator.Candidates(spec with { Filter = other.Spec.Filter }, game, chooser);
            pools[i] = live;
            minima[i] = req.MinTargets;
        }

        if (independent is { } test)
        {
            // With one existential condition and independent single picks the
            // total has two outcomes. One witness of each outcome is enough.
            if (!Fill(fixedSlots.Count)) yield break;
            var baseMatch = slots.SelectMany(slot => slot).Any(test.Matches);
            yield return Quote(card, slots, read);
            if (fixedSlots.SelectMany(slot => slot).Any(test.Matches)) yield break;
            for (var i = fixedSlots.Count; i < pools.Length; i++)
            {
                if (pools[i].FirstOrDefault(test.Matches) is not { } matched) continue;
                if (!baseMatch)
                {
                    slots[i] = [matched];
                    yield return Quote(card, slots, read);
                }
                break;
            }
            if (baseMatch)
            {
                for (var i = fixedSlots.Count; i < pools.Length; i++)
                {
                    if (pools[i].FirstOrDefault(item => !test.Matches(item)) is not { } unmatched) yield break;
                    slots[i] = [unmatched];
                }
                yield return Quote(card, slots, read);
            }
            yield break;
        }

        if (Fill(fixedSlots.Count)) yield return Quote(card, slots, read);
        for (var i = fixedSlots.Count; i < requests.Count; i++)
        {
            if (requests[i] is not { MaxTargets: > 0 } req || pools[i].Count == 0) continue;
            if (!Fill(fixedSlots.Count, stop: i)) continue;
            if (req.ControlledByRequest == i - 1 && i - 1 >= fixedSlots.Count && minima[i - 1] == 1 && minima[i] == 1
                && requests[i - 1] is { ControlledByRequest: null, DistinctFromRequest: null }
                && req.DistinctFromRequest is null)
            {
                // A cheap creature in the later slot can require changing the
                // earlier controller choice. Index the earlier slot once.
                var earlier = pools[i - 1].ToLookup(TargetCollection.ControllerNamedBy);
                foreach (var candidate in pools[i])
                {
                    if (earlier[TargetCollection.ControllerNamedBy(candidate)].FirstOrDefault() is not { } owner) continue;
                    slots[i - 1] = [owner];
                    slots[i] = [candidate];
                    if (Fill(i + 1)) yield return Quote(card, slots, read);
                }
                if (!Fill(fixedSlots.Count, stop: i)) continue;
            }
            var permitted = Permitted(i).ToArray();
            var count = Math.Max(1, minima[i]);
            if (permitted.Length < count) continue;

            var ranked = new List<(object Target, int Price)>();
            foreach (var candidate in permitted)
            {
                slots[i] = count == 1 ? [candidate] : [candidate, .. permitted.Where(item => item != candidate).Take(count - 1)];
                if (!Fill(i + 1)) continue;
                var price = Quote(card, slots, read);
                yield return price;
                if (req.MaxTargets > count) ranked.Add((candidate, price.Mana.CheapestTotal));
            }

            if (ranked.Count <= count) continue;
            var picks = ranked.OrderBy(option => option.Price).Select(option => option.Target).ToArray();
            for (var size = count + 1; size <= Math.Min(req.MaxTargets, picks.Length); size++)
            {
                slots[i] = new ArraySegment<object>(picks, 0, size);
                if (Fill(i + 1)) yield return Quote(card, slots, read);
            }
        }

        bool Fill(int from, int? stop = null)
        {
            for (var j = from; j < (stop ?? slots.Length); j++)
            {
                slots[j] = [];
                if (minima[j] == 0) continue;
                slots[j] = Permitted(j).Take(minima[j]).ToArray();
                if (slots[j].Count < minima[j]) return false;
            }
            return true;
        }

        IEnumerable<object> Permitted(int index)
        {
            var req = requests[index]!;
            IEnumerable<object> available = pools[index];
            if (req.DistinctFromRequest is { } other) available = available.Where(o => !slots[other].Contains(o));
            if (req.ControlledByRequest is { } controller)
                available = available.Where(o => slots[controller].Select(TargetCollection.ControllerNamedBy)
                    .Any(p => ReferenceEquals(p, TargetCollection.ControllerNamedBy(o))));
            return available;
        }
    }
}
