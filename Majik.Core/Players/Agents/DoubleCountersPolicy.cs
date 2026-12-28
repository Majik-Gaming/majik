using Majik.Core.Abilities;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Game.Offering;
using Majik.Core.Services;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;

namespace Majik.Core.Players.Agents;

/// <summary>One public-board valuation of a counter doubling (CR 701.10e), for casts, modes, activations and target choices.</summary>
internal static class DoubleCountersPolicy
{
    internal static bool? Worth(IActivatedAbility ability, GameContext game)
    {
        if (ability is not ActivatedAbility
            { Definition: ActivatedAbilityDef { Effect: EffectDef.DoubleCounters effect } frame, Source: ICard source })
            return null;
        if (SacrificeTarget(frame) is not null && ability.Costs.Any(cost => cost is ISacrificeChoiceCost))
            return null; // The sacrifice trade weighs this doubling with its payment.
        var price = frame.Costs.OfType<CostDef.Mana>().Sum(cost => ManaCost.Parse(cost.Cost).CheapestTotal);
        return Evaluate(effect, new TargetChooser(game.Self, source), game,
            effect.Who is Affected.Target target ? frame.Targets[target.Slot] : null, price);
    }

    internal static bool? Worth(EffectDef? effect, Func<int, TargetSpec> spec, TargetChooser chooser, GameContext game)
    {
        if (effect is not EffectDef.DoubleCounters doubling) return null;
        return Evaluate(doubling, chooser, game, doubling.Who is Affected.Target target ? spec(target.Slot) : null);
    }

    internal static bool? WorthKicker(SpellDefinition printed, ICard source, GameContext game)
    {
        var kicked = printed.Kicked!;
        var chooser = new TargetChooser(game.Self, source, SourceIsSpell: true);
        var extras = Doublings(kicked.Effect).Except(Doublings(printed.Effect)).ToArray();
        if (extras.Length == 0) return null;
        if (kicked.Effect is EffectDef.Sequence sequence
            && !sequence.Steps.Where(step => step is not EffectDef.DoubleCounters).SequenceEqual(OtherSteps(printed.Effect)))
            return null;
        return extras.Any(effect => Worth(effect, slot => kicked.TargetRequests[slot].Spec, chooser, game) == true);

        static IEnumerable<EffectDef.DoubleCounters> Doublings(EffectDef? effect)
        {
            if (effect is EffectDef.DoubleCounters doubling) return [doubling];
            return (effect as EffectDef.Sequence)?.Steps.OfType<EffectDef.DoubleCounters>() ?? [];
        }

        static IEnumerable<EffectDef> OtherSteps(EffectDef? effect)
        {
            if (effect is EffectDef.Sequence sequence) return sequence.Steps.Where(step => step is not EffectDef.DoubleCounters);
            return effect is null or EffectDef.DoubleCounters ? [] : [effect];
        }
    }

    internal static IReadOnlyList<IAdditionalCost>? PayableKicker(ICard card, IAlternativeCost? alternative, GameContext game)
    {
        if (PrintedCastCosts.Kicker(card) is null
            || game.SpellDefinitions?.Invoke(card, game.Self) is not { Kicked: not null } printed
            || WorthKicker(printed, card, game) != true) return null;
        var option = CastOptions.Candidates(game.Self, game).FirstOrDefault(candidate =>
            candidate.Card == card && candidate.Kind == CastOptions.KickedKind && Equals(candidate.Alternative, alternative));
        return option is null ? null : new OfferDryRun(game, game.Self.Game?.Services.Effects).Offer(option)?.Additional;
    }

    private static bool? Evaluate(EffectDef.DoubleCounters effect, TargetChooser chooser, GameContext game, TargetSpec? spec,
        int price = 0)
    {
        var worth = Forecast(effect, game, game.Self, chooser.Source, _ => spec is null ? 0
            : WorthCandidates(TargetEvaluator.Candidates(spec, game, chooser), spec.Min, spec.Max, game.Self, effect.Counter));
        return worth is { } value ? value > 0 && value >= price : null;
    }

    internal static double? Forecast(EffectDef.DoubleCounters effect, GameContext game, Player self, object? source,
        Func<Affected.Target, double> worthTarget)
    {
        if (effect.Who is Affected.Target target) return worthTarget(target);
        if (effect.Who is Affected.Each group) return Group(game, self, group, effect.Counter);
        if (effect.Who is Affected.AttachedHost) return Value((source as Permanent)?.AttachedTo, self, effect.Counter);
        return effect.Who.AsAntecedent == Referent.Source ? Value(source, self, effect.Counter) : null;
    }

    internal static IReadOnlyList<object>? Pick(Player self, TargetRequest request)
    {
        if (request.CopyRetarget is not null) return null;
        if (Aimed(request, request.RequirementIndex) is not { } doubling) return null;
        return [.. request.LegalCandidates.Select(candidate => (Candidate: candidate, Worth: Value(candidate, self, doubling.Counter)))
            .OrderByDescending(candidate => candidate.Worth).Take(request.MaxTargets)
            .Where((pick, index) => index < request.MinTargets || pick.Worth > 0)
            .Select(pick => pick.Candidate)];
    }

    internal static EffectDef.DoubleCounters? Aimed(TargetRequest request, int slot)
    {
        // A mode's request carries the doubling for its own slot. Its prompt index is relative to the chosen modes.
        if (request.ModeIndex.HasValue && request.Effect is EffectDef.DoubleCounters chosen) return chosen;
        return At(request.Effect, request.PrintedSlot ?? slot);
    }

    internal static EffectDef.DoubleCounters? At(EffectDef? effect, int slot)
    {
        if (effect is EffectDef.DoubleCounters { Who: Affected.Target target } doubling && target.Slot == slot)
            return doubling;
        if (effect is EffectDef.Sequence sequence)
            foreach (var step in sequence.Steps)
                if (At(step, slot) is { } found) return found;
        return null;
    }

    internal static double WorthCandidates(IEnumerable<object> candidates, int minimum, int maximum, Player self, CounterType? kind) =>
        candidates.Select(candidate => Value(candidate, self, kind)).OrderDescending().Take(maximum)
            .Select((value, index) => index < minimum ? value : Math.Max(0, value)).Sum();

    internal static (EffectDef.DoubleCounters Effect, TargetSpec Spec)? SacrificeTarget(ActivatedAbilityDef frame) =>
        frame is { Effect: EffectDef.DoubleCounters { Who: Affected.Target { Slot: 0 } } doubling,
            Targets: [{ Max: 1 } spec] } ? (doubling, spec) : null;

    internal static double BestTargetValue(EffectDef.DoubleCounters doubling, TargetSpec spec, TargetChooser chooser,
        GameContext game, Predicate<Permanent> sacrificed, out object? aim)
    {
        var best = 0.0;
        aim = null;
        foreach (var candidate in TargetEvaluator.Candidates(spec, game, chooser))
        {
            if (candidate is not Permanent permanent || sacrificed(permanent)) continue;
            var worth = Value(permanent, game.Self, doubling.Counter);
            if (worth <= best) continue;
            best = worth;
            aim = permanent;
        }
        return best;
    }

    internal static double Group(GameContext game, Player self, Affected.Each group, CounterType? kind)
    {
        var worth = 0.0;
        foreach (var player in game.AllPlayers)
            foreach (var card in player.Zones.Battlefield.CardsView)
                if (card is Permanent { IsPresentOnBattlefield: true } permanent && group.Includes(permanent, self))
                    worth += Value(permanent, self, kind);
        return worth;
    }

    internal static double Value(object? candidate, Player self, CounterType? kind)
    {
        if (candidate is not Permanent { IsPresentOnBattlefield: true, Controller: { } controller } permanent
            || !permanent.Counters.HasAny) return 0;
        var sameSide = controller == self || self.Game?.AreOpponents(self.Id, controller.Id) == false;
        if (kind is { } selected) return ValueOf(selected, permanent.Counters.Count(selected));
        var total = 0.0;
        foreach (var (type, count) in permanent.Counters.All)
            total += ValueOf(type, count);
        return total;

        double ValueOf(CounterType type, int count)
        {
            if (count <= 0 || !CountersService.CanPut(new Effects.CounterAddIntent(permanent, type, count) { PutBy = self }))
                return 0;
            var magnitude = type == CounterType.Charge && StationPolicy.NextSymbol(permanent, count) is { } threshold
                && count * 2L >= threshold ? count + 3.0 : count;
            var worth = CounterWords.HolderValue(permanent, type) * (sameSide ? magnitude : -magnitude);
            // What a marker does is its own card's business: more of an opponent's is never a gain (a bomb they are fusing).
            return !sameSide && worth > 0 && CounterWords.ForDoubling(type) is { Kind: CounterWordKind.Marker } ? 0 : worth;
        }
    }
}
