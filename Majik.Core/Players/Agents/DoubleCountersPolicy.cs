using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Services;
using Majik.Core.Targeting;

namespace Majik.Core.Players.Agents;

/// <summary>One public-board valuation of a counter doubling (CR 701.10e), for casts, modes, activations and target choices.</summary>
internal static class DoubleCountersPolicy
{
    internal static bool? Worth(IActivatedAbility ability, GameContext game) =>
        ability is ActivatedAbility { Definition: ActivatedAbilityDef { Effect: EffectDef.DoubleCounters effect } frame, Source: ICard source }
            ? Evaluate(effect, game, source, target => ForTarget(effect, frame.Targets[target.Slot], new TargetChooser(game.Self, source), game))
            : null;

    internal static bool? Worth(EffectDef? effect, Func<int, TargetSpec> spec, TargetChooser chooser, GameContext game)
    {
        if (effect is not EffectDef.DoubleCounters doubling) return null;
        return Evaluate(doubling, game, chooser.Source, target => ForTarget(doubling, spec(target.Slot), chooser, game));
    }

    private static double ForTarget(EffectDef.DoubleCounters effect, TargetSpec spec, TargetChooser chooser, GameContext game) =>
        WorthCandidates(TargetEvaluator.Candidates(spec, game, chooser), spec.Min, spec.Max, game.Self, effect.Counter);

    private static bool? Evaluate(EffectDef.DoubleCounters effect, GameContext game, object? source,
        Func<Affected.Target, double> worthTarget) =>
        Forecast(effect, game, game.Self, source, worthTarget) is { } worth ? worth > 0 : null;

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
        var (effect, slot) = TargetEffect.InstructionOf(request.Effect, request, request.PrintedSlot ?? request.RequirementIndex);
        if (At(effect, slot) is not { } doubling) return null;
        return [.. request.LegalCandidates.Select(candidate => (Candidate: candidate, Worth: Value(candidate, self, doubling.Counter)))
            .OrderByDescending(candidate => candidate.Worth).Take(request.MaxTargets)
            .Where((pick, index) => index < request.MinTargets || pick.Worth > 0)
            .Select(pick => pick.Candidate)];
    }

    private static EffectDef.DoubleCounters? At(EffectDef? effect, int slot)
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
        {
            var value = ValueOf(type, count);
            if (sameSide && value < 0) return value;
            total += value;
        }
        return total;

        double ValueOf(CounterType type, int count)
        {
            if (count <= 0 || !CountersService.CanPut(new Effects.CounterAddIntent(permanent, type, count) { PutBy = self }))
                return 0;
            var harmful = type == CounterType.MinusOneMinusOne || type == CounterType.Stun;
            var magnitude = type == CounterType.Charge && StationPolicy.NextSymbol(permanent, count) is { } threshold
                && count * 2L >= threshold ? count + 3.0 : count;
            return harmful == sameSide ? -magnitude : magnitude;
        }
    }
}
