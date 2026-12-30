using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Spells;
using Majik.Core.Targeting;

namespace Majik.Core.Players.Agents;

/// <summary>Values each announced request against the instruction that names it (CR 601.2c, 608.2c).</summary>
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
        or EffectDef.ReturnSelfToOwnersHand or EffectDef.Exile { Who: Affected.Target, UntilSourceLeaves: null }
        || TurnChangeRows.Of(step, anySlot: true) is { Amount: null, Who: Affected.Target or Affected.Each or Affected.ThisObject };

    internal static int Project(EffectDef step, GameContext game, ICard? source, object? target, Func<Permanent, bool>? givesUp)
    {
        if (JoinedTargets.Slot(step) is not null) return target is null ? 0 : Score(step, game, target);
        var bearer = source as Permanent;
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
        GameContext game, TargetChooser chooser, Func<Permanent, bool>? givesUp = null)
    {
        if (!Reads(joined)) return null;
        var first = spec(0);
        var second = spec(1);
        var a = Offer(0, first);
        var b = Offer(1, second);
        if (a.Count < first.Min || b.Count < second.Min) return (int.MinValue, null);
        var other = second.Rules.DistinctFromRequest == 0;
        var (value, aim) = Best(first, a, null);
        if (other && first.Max == 1 && second.Max == 1)
        {
            // Only the best two in slot two matter. At most one can be excluded by a choice in slot one.
            var full = Best(second, b, null);
            var fallback = Best(second, b, full.Aim);
            var best = int.MinValue;
            foreach (var (candidate, score) in a)
            {
                var next = ReferenceEquals(candidate, full.Aim) ? fallback.Value : full.Value;
                if (next == int.MinValue || score + next <= best) continue;
                (best, aim) = (score + next, candidate);
            }
            value = best;
        }
        else
        {
            var next = Best(second, b, null).Value;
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
                    result.Add((candidate, Score(step, game, candidate)));
            return result;
        }
    }

    private static (int Value, object? Aim) Best(TargetSpec spec, List<(object Candidate, int Value)> pool, object? excluded)
    {
        var picks = pool.Where(pick => !ReferenceEquals(pick.Candidate, excluded))
            .OrderByDescending(pick => pick.Value).Take(spec.Max).ToArray();
        if (picks.Length < spec.Min) return (int.MinValue, null);
        return (picks.Take(spec.Min).Sum(pick => pick.Value) + picks.Skip(spec.Min).Sum(pick => Math.Max(0, pick.Value)),
            picks.Length == 0 || spec.Min == 0 && picks[0].Value <= 0 ? null : picks[0].Candidate);
    }

    internal static IReadOnlyList<object>? Pick(GameContext game, TargetRequest request)
    {
        var (effect, slot) = TargetEffect.PlayerInstruction(game, request);
        if (effect is not EffectDef.Instructions joined || !Reads(joined) || ForSlot(joined, slot) is not { } step) return null;
        if (request.LegalCandidates.Count < request.MinTargets) return null;
        return [.. request.LegalCandidates.Select(candidate => (Candidate: candidate, Value: Score(step, game, candidate)))
            .OrderByDescending(pick => pick.Value).Take(request.MaxTargets)
            .Where((pick, index) => index < request.MinTargets || pick.Value > 0).Select(pick => pick.Candidate)];
    }
}
