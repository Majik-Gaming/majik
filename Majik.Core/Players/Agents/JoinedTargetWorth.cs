using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Spells;
using Majik.Core.Targeting;

namespace Majik.Core.Players.Agents;

/// <summary>Values each announced request against the instruction that names it (CR 601.2c, 608.2c). What ends at cleanup
/// counts for the cast or activation only when it matters now (<see cref="TurnChangePolicy.MattersNow"/>), so an instant waits
/// for its moment. Two requests for different objects are chosen as a pair, and an object the first instruction moves
/// is worth nothing to the second (CR 400.7).</summary>
internal static class JoinedTargetWorth
{
    internal static bool Reads(EffectDef.Instructions joined) =>
        joined.Steps.Count is 2 or 3 && !joined.ReadsAnnouncedX && !OrderedSteps.HasPermanentRider(joined)
        && ForSlot(joined, 0) is not null && ForSlot(joined, 1) is not null;

    private static EffectDef? ForSlot(EffectDef.Instructions joined, int slot)
    {
        foreach (var step in joined.Steps)
            if (JoinedTargets.Slot(step) == slot) return step;
        return null;
    }

    internal static bool SupportsStep(EffectDef step) => step is EffectDef.ReturnFromGraveyard { Who: Affected.Target }
        or EffectDef.ReturnToOwnersHand { Who: Affected.Target } or EffectDef.Tap { Who: Affected.Target }
        or EffectDef.CreateRole { Host: Affected.Target }
        or EffectDef.ChangeColors
        or EffectDef.ReturnSelfToOwnersHand or EffectDef.Exile { Who: Affected.Target, UntilSourceLeaves: null }
        || TurnChangeRows.Of(step, anySlot: true) is { Amount: null, Who: Affected.Target or Affected.Each or Affected.ThisObject };

    internal static int Project(EffectDef step, GameContext game, ICard? source, object? target, Func<Permanent, bool>? givesUp)
    {
        if (JoinedTargets.Slot(step) is not null) return target is null ? 0
            : step is EffectDef.CreateRole role && givesUp is not null
                ? RoleAndIncubatorPolicy.RoleGain(role, game, target) : Score(step, game, target);
        var bearer = source as Permanent;
        if (step is EffectDef.ChangeColors colors && bearer is { IsPresentOnBattlefield: true } && givesUp?.Invoke(bearer) != true)
            return colors.InstructionValue(game, bearer, givesUp);
        if (step is EffectDef.ReturnSelfToOwnersHand && bearer is { IsPresentOnBattlefield: true }
            && givesUp?.Invoke(bearer) != true) return -SacrificeTradePolicy.Value(bearer);
        if (TurnChangeRows.Of(step) is not { } change) return 0;
        if (change.Who is Affected.ThisObject)
            return bearer is { IsPresentOnBattlefield: true } && givesUp?.Invoke(bearer) != true
                && TurnChangePolicy.ServesNow(change, bearer, game) ? BoundStepWorth.ForStep(step, game, bearer) : 0;
        if (change.Who is not Affected.Each group) return 0;
        var value = 0;
        foreach (var player in game.AllPlayers)
            foreach (var card in player.Zones.Battlefield.CardsView)
                if (card is Permanent permanent && givesUp?.Invoke(permanent) != true
                    && group.Includes(permanent, game.Self, bearer) && TurnChangePolicy.ServesNow(change, permanent, game))
                    value += BoundStepWorth.ForStep(step, game, permanent);
        return value;
    }

    internal static int Score(EffectDef step, GameContext game, object candidate)
    {
        if (step is EffectDef.ReturnFromGraveyard back) return GraveyardReturnPolicy.TargetValue(back, candidate, game.Self);
        if (step.InstructionTargetValue(game, candidate) is { } value) return value;
        if (step is EffectDef.CounterSpell && candidate is ISpell spell)
            return TargetPoolDefaults.IsCounterable(spell) && spell.Card is { } card
                ? Sign(game, spell.Controller, helpful: false) * (SacrificeTradePolicy.CardValue(card) + 2) : 0;
        if (step is EffectDef.PlayersDraw { Count: QuantityDef.Fixed draw } && candidate is Player player)
        {
            var count = PairedDrawPolicy.Expected(player, draw.Value);
            var runsOut = count > player.Zones.Library.Count
                || player == game.Self && count > 0 && count == player.Zones.Library.Count;
            var worth = runsOut ? -SacrificeGain.Win : count;
            return Sign(game, player, helpful: true) * worth;
        }
        if (candidate is Permanent { IsPresentOnBattlefield: true } permanent)
        {
            if (step is EffectDef.PutCounters put) return CounterPlacementWorth.Project(permanent, game.Self, put);
            if (OrderedSteps.ChangedPermanent(JoinedTargets.Local(step)) is Affected.Target && step is not EffectDef.RestrictCombat)
                return BoundStepWorth.ForStep(JoinedTargets.Local(step), game, permanent);
            if (step.DescribeRecipientChange() is { } change && RequiredTargetsPolicy.Touches(change, permanent))
                return Sign(game, permanent.Controller, change.Helps) * SacrificeTradePolicy.Value(permanent);
            if (step is EffectDef.RestrictCombat)
                return Sign(game, permanent.Controller, helpful: false);
        }
        if (step is EffectDef.DealDamage { Amount: QuantityDef.Fixed damage } && candidate is Player victim)
            return Sign(game, victim, helpful: false) * damage.Value;
        return 0;
    }

    private static int Sign(GameContext game, Player? controller, bool helpful) =>
        ContextOpponents.AreOpposed(game.Self, controller) == helpful ? -1 : 1;

    internal static (int Value, object? Aim)? Value(EffectDef.Instructions joined, Func<int, TargetSpec> spec,
        GameContext game, TargetChooser chooser, Func<Permanent, bool>? givesUp = null, bool sorcery = false)
    {
        if (!Reads(joined)) return null;
        sorcery |= chooser is { SourceIsSpell: true, Source: ICard card } && CurrentCharacteristics.HasType(card, CardType.Sorcery);
        var first = spec(0);
        var second = spec(1);
        var a = Offer(0, first);
        var b = Offer(1, second);
        if (a.Count < first.Min || b.Count < second.Min) return (int.MinValue, null);
        var other = second.Rules.DistinctFromRequest == 0;
        var (value, aim) = Best(a, first.Min, first.Max, null);
        if (DamageFromFirstTarget(joined))
            (value, aim) = BestManaValuePair(game, a, b.Select(pick => pick.Candidate));
        else if ((other || Moves(ForSlot(joined, 0)!)) && first.Max == 1 && second.Max == 1)
        {
            (value, aim) = BestPair(a, b, second.Min, mustDiffer: other);
            if (first.Min == 0 && Best(b, second.Min, 1, null).Value is var alone && alone >= value) (value, aim) = (alone, null);
        }
        else
        {
            var next = Best(b, second.Min, second.Max, null).Value;
            if (value == int.MinValue || next == int.MinValue) return (int.MinValue, null);
            value += next;
        }

        if (value == int.MinValue) return (value, null);
        var riders = SequenceWorth.Untargeted(joined, game, chooser.Source as ICard, givesUp);
        return (riders == int.MinValue ? riders : value + riders, aim);

        List<(object Candidate, int Value)> Offer(int slot, TargetSpec target)
        {
            var step = ForSlot(joined, slot)!;
            var result = new List<(object, int)>();
            foreach (var candidate in TargetEvaluator.Candidates(target, game, chooser))
                if (candidate is not Permanent permanent || givesUp?.Invoke(permanent) != true)
                    result.Add((candidate, ScoreNow(step, candidate)));
            return result;
        }

        int ScoreNow(EffectDef step, object candidate)
        {
            var score = Score(step, game, candidate);
            return score > 0 && Brief(step) is { } change && candidate is Permanent permanent
                && !TurnChangePolicy.MattersNow(change, permanent, game, sorcery) ? 0 : score;
        }
    }

    internal static bool DamageFromFirstTarget(EffectDef.Instructions joined) =>
        joined.Steps is [EffectDef.Destroy { Who: Affected.Target { Slot: 0 } },
            EffectDef.DealDamage { Amount: QuantityDef.TargetPermanentManaValue { Slot: 0 }, Recipient: Affected.Target { Slot: 1 } }];

    private static (int Value, object? Aim) BestManaValuePair(GameContext game,
        IEnumerable<(object Candidate, int Value)> firsts, IEnumerable<object> seconds)
    {
        var creatures = seconds.OfType<Permanent>().Select(permanent => (
            Card: permanent, Threshold: CombatAbilities.HasIndestructible(permanent) ? int.MaxValue
                : Math.Max(1, permanent.GetEffectiveToughness() - permanent.MarkedDamage),
            Value: Sign(game, permanent.Controller, helpful: false) * SacrificeTradePolicy.Value(permanent)))
            .OrderBy(creature => creature.Threshold).ToArray();
        var best = (Value: int.MinValue, Aim: (object?)null);
        if (creatures.Length == 0) return best;

        var artifacts = firsts.Where(pick => pick.Candidate is Permanent)
            .Select(pick => (Card: (Permanent)pick.Candidate, Removal: pick.Value))
            .Select(pick => (pick.Card, pick.Removal, Amount: pick.Card.GetEffectiveManaValue()))
            .OrderBy(pick => pick.Amount);
        var damageTargets = creatures.Select(pick => pick.Card).ToHashSet();
        var ranked = (Card: (Permanent?)null, Value: int.MinValue, Other: int.MinValue);
        var next = 0;
        foreach (var (artifact, removal, amount) in artifacts)
        {
            // With increasing damage, each creature enters the running ranking at most once.
            while (next < creatures.Length && creatures[next].Threshold <= amount)
            {
                var (card, _, worth) = creatures[next++];
                if (worth > ranked.Value) ranked = (card, worth, ranked.Value);
                else if (worth > ranked.Other) ranked.Other = worth;
            }
            // A creature that survives or is itself destroyed can be named for zero damage value.
            var bonus = ranked.Card == artifact ? Math.Max(0, ranked.Other) : ranked.Value;
            if (next < creatures.Length || bonus < 0 && damageTargets.Contains(artifact)) bonus = Math.Max(0, bonus);
            if (removal + bonus > best.Value) best = (removal + bonus, artifact);
        }
        return best;
    }

    private static int DependentDamageScore(GameContext game, Permanent prior, object candidate)
    {
        if (candidate is not Permanent creature || prior == creature || CombatAbilities.HasIndestructible(creature)
            || prior.GetEffectiveManaValue() < Math.Max(1, creature.GetEffectiveToughness() - creature.MarkedDamage))
            return 0;
        return Sign(game, creature.Controller, helpful: false) * SacrificeTradePolicy.Value(creature);
    }

    private static TurnChange? Brief(EffectDef step) => TurnChangeRows.Of(step, anySlot: true);

    // It is another object, or gone, when the next instruction looks for it (CR 400.7, 608.2b).
    private static bool Moves(EffectDef step) => step is EffectDef.ReturnFromGraveyard or EffectDef.ReturnToOwnersHand
        or EffectDef.Destroy or EffectDef.Exile;

    // Only the best two in slot two matter. At most one can be excluded by a choice in slot one.
    private static (int Value, object? Aim) BestPair(List<(object Candidate, int Value)> firsts,
        List<(object Candidate, int Value)> seconds, int secondMin, bool mustDiffer)
    {
        var full = Best(seconds, secondMin, 1, null);
        var top = seconds.Count == 0 ? null : seconds.MaxBy(pick => pick.Value).Candidate;
        var fallback = Best(seconds, secondMin, 1, top).Value;
        if (!mustDiffer) fallback = Math.Max(fallback, 0);
        var best = (Value: int.MinValue, Aim: (object?)null);
        foreach (var (candidate, score) in firsts)
        {
            var next = ReferenceEquals(candidate, top) ? fallback : full.Value;
            if (next != int.MinValue && score + next > best.Value) best = (score + next, candidate);
        }
        return best;
    }

    private static (int Value, object? Aim) Best(List<(object Candidate, int Value)> pool, int min, int max, object? excluded)
    {
        var picks = pool.Where(pick => !ReferenceEquals(pick.Candidate, excluded))
            .OrderByDescending(pick => pick.Value).Take(max).ToArray();
        if (picks.Length < min) return (int.MinValue, null);
        return (picks.Take(min).Sum(pick => pick.Value) + picks.Skip(min).Sum(pick => Math.Max(0, pick.Value)),
            picks.Length == 0 || min == 0 && picks[0].Value <= 0 ? null : picks[0].Candidate);
    }

    internal static IReadOnlyList<object>? Pick(GameContext game, TargetRequest request)
    {
        var (effect, slot) = TargetEffect.PlayerInstruction(game, request);
        if (effect is not EffectDef.Instructions joined || !Reads(joined) || ForSlot(joined, slot) is not { } step) return null;
        if (request.LegalCandidates.Count < request.MinTargets) return null;
        var gone = slot == 1 && Moves(ForSlot(joined, 0)!) ? request.EarlierPicks : [];
        var picks = request.LegalCandidates.Select(candidate => (Candidate: candidate, Value: Rank(step, candidate))).ToList();
        if (slot == 0 && request is { MinTargets: 1, MaxTargets: 1, LaterRelated: { MaxTargets: 1 } later }
            && ForSlot(joined, 1) is { } next)
        {
            var pair = DamageFromFirstTarget(joined) ? BestManaValuePair(game, picks, later.LegalCandidates)
                : BestPair(picks, [.. later.LegalCandidates.Select(candidate => (candidate, Rank(next, candidate)))],
                    later.MinTargets, mustDiffer: true);
            if (pair.Aim is { } aim) return [aim];
        }
        return [.. picks.OrderByDescending(pick => pick.Value).Take(request.MaxTargets)
            .Where((pick, index) => index < request.MinTargets || pick.Value > 0).Select(pick => pick.Candidate)];

        int Rank(EffectDef instruction, object candidate)
        {
            if (gone.Contains(candidate)) return 0;
            if (slot == 1 && DamageFromFirstTarget(joined) && request.EarlierPicks is [Permanent prior])
                return DependentDamageScore(game, prior, candidate);
            var score = Score(instruction, game, candidate);
            return score > 0 && Brief(instruction) is { } change && candidate is Permanent permanent
                && TurnChangePolicy.MattersNow(change, permanent, game, sorcery: true) ? score + MattersMost : score;
        }
    }

    // More than a change is worth on any one permanent: first one it matters for now.
    private const int MattersMost = 1000;
}
