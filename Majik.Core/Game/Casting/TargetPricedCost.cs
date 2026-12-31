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

    internal static Kind For(ICard card, Player caster, GameContext game, SpellFace? face = null)
    {
        using var readFace = card is Card concrete && face is not null ? concrete.ReadAsFace(face) : null;
        var kind = Kind.None;
        var own = card.Abilities;
        for (var i = 0; i < own.Count; i++)
        {
            if (own[i] is CostReductionAbility { ReadsTargets: true }) return Kind.Conditional;
            if (own[i] is CostModifierAbility { Definition: { Lifetime: ModifierLifetime.ThisSpell, Targets: { } aims } rule })
            {
                if (aims.Beyond is null || rule.Operation == CostOperation.Reduce) return Kind.Conditional;
                kind = Kind.CountIncrease;
            }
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
                    if (rule.Targets.Beyond is null || rule.Operation == CostOperation.Reduce) return Kind.Conditional;
                    kind = Kind.CountIncrease;
                }
            }
        }
        return kind;
    }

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
        var kind = For(card, proposal.Caster, context.Game, context.Face);
        if (kind == Kind.None) return read();

        if (TargetSeatLayout.Bind(requests, context.Game, proposal.Caster) is { } seats)
            requests = seats.Expand(requests);
        TotalCost? best = null;
        var bestPayable = false;
        foreach (var price in Trials(proposal, context.Game, requests, [], read))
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
        IReadOnlyList<TargetRequest?> requests, IReadOnlyList<IReadOnlyList<object>> fixedSlots, Func<TotalCost> read)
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

        if (Fill(fixedSlots.Count)) yield return Quote(card, slots, read);
        for (var i = fixedSlots.Count; i < requests.Count; i++)
        {
            if (requests[i] is not { MaxTargets: > 0 } req || pools[i].Count == 0) continue;
            if (!Fill(fixedSlots.Count, stop: i)) continue;
            var earlier = req.DistinctFromRequest is { } prior ? slots[prior] : [];
            var permitted = pools[i].Where(item => !earlier.Contains(item)).ToArray();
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
                var req = requests[j]!;
                IEnumerable<object> available = pools[j];
                if (req.DistinctFromRequest is { } other) available = available.Where(o => !slots[other].Contains(o));
                if (req.ControlledByRequest is { } controller)
                    available = available.Where(o => slots[controller].Select(TargetCollection.ControllerNamedBy)
                        .Any(p => ReferenceEquals(p, TargetCollection.ControllerNamedBy(o))));
                slots[j] = available.Take(minima[j]).ToArray();
                if (slots[j].Count < minima[j]) return false;
            }
            return true;
        }
    }
}
