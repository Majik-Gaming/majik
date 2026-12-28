using Majik.Core.Definitions;
using Majik.Core.Players;

namespace Majik.Core.Effects;

public sealed partial class ReplacementBus
{
    internal int ApplyLifeGain(Player player, int amount)
    {
        var bounds = StandingLifeGain(player, amount, out var intent);
        return bounds is { } range && range.Min == range.Max ? range.Min : Apply(intent!)?.Amount ?? 0;
    }

    // CR 614.6, 616.1. Forecast the choice most favorable to the affected player
    // by default, and the least favorable when judging whether a payment is safe.
    internal int? PreviewLifeGain(Player player, int amount, bool minimum = false)
    {
        if (player.HasLost || amount <= 0) return 0;
        if (StandingLifeGain(player, amount, out var intent) is { } range)
            return AsLifeChange(player, minimum ? range.Min : range.Max, minimum);

        return PreviewOtherLifeReplacements(intent!, minimum);
    }

    private int? PreviewOtherLifeReplacements(LifeGainIntent intent, bool minimum)
    {
        var (orders, complete) = PreviewOrders(intent, [], maxOrders: 120);
        if (!complete || orders.Count == 0) return null;
        int Delta(ReplacementOrder<LifeGainIntent> order) => AsLifeChange(intent.Target, order.Result?.Amount ?? 0, minimum);
        return minimum ? orders.Min(Delta) : orders.Max(Delta);
    }

    private int AsLifeChange(Player player, int amount, bool minimum)
    {
        if (amount >= 0 || !Has<LifeLossIntent>()) return amount;
        var (orders, complete) = PreviewOrders(new LifeLossIntent(player, -amount), [], maxOrders: 120);
        if (!complete || orders.Count == 0) return amount;
        int Lost(ReplacementOrder<LifeLossIntent> order) => Math.Max(0, order.Result?.Amount ?? 0);
        return -(minimum ? orders.Max(Lost) : orders.Min(Lost));
    }

    // A standing arithmetic rewrite has no side effects and cannot become
    // eligible because of another rewrite. Scan its sources once (CR 614.5).
    private (int Min, int Max)? StandingLifeGain(Player player, int amount, out LifeGainIntent? intent)
    {
        intent = null;
        var terms = new LifeGainTerms();
        var needsBus = false;
        foreach (var raw in _effects)
        {
            if (raw is not IReplacementEffect<LifeGainIntent> effect || ItsAbilityIsLost(raw)
                || !effect.Applies(intent ??= new(player, amount), [])) continue;
            if (effect.IsProhibition) return UnwrapLifeGain(effect) is CantGainLife ? (0, 0) : null;
            if (LifeArithmetic(effect) is { } rewrite) terms.Add(rewrite);
            else needsBus = true;
        }
        return needsBus ? null : terms.Range(amount);
    }

    private static LifeGainReplacement? LifeArithmetic(object effect) => UnwrapLifeGain(effect) as LifeGainReplacement;

    private static object UnwrapLifeGain(object effect) =>
        effect is FaceReplacement<LifeGainIntent> face ? face.Inner : effect;

    private static IReadOnlyList<ReplacementChoice<TIntent>>? LifeGainChoices<TIntent>(
        LifeGainIntent gain, List<IReplacementEffect<TIntent>> eligible) where TIntent : class
    {
        if (eligible[0].IsProhibition) return [];
        var terms = new LifeGainTerms();
        foreach (var effect in eligible)
        {
            if (LifeArithmetic(effect) is not { } rewrite) return null;
            terms.Add(rewrite);
        }
        var range = terms.Range(gain.Amount);
        if (range.Min == range.Max) return [];

        // CR 616.1f: choose one effect, then check again. Identical rewrites
        // leave the same options and do not consume any standing ability.
        return eligible.DistinctBy(e => (LifeArithmetic(e)!.Change, LifeArithmetic(e)!.Number))
            .Select(effect =>
            {
                var next = LifeArithmetic(effect)!.Replace(gain, []);
                var rest = new LifeGainTerms();
                if (next.Amount > 0)
                    foreach (var other in eligible)
                        if (!ReferenceEquals(effect, other)) rest.Add(LifeArithmetic(other)!);
                var (min, max) = next.Amount <= 0 ? (next.Amount, next.Amount) : rest.Range(next.Amount);
                var detail = min == max
                    ? ((IReplaceableEvent)(gain with { Amount = max })).Outcome
                    : ((IReplaceableEvent)next).Outcome + " before remaining replacements";
                return (Best: max, Choice: new ReplacementChoice<TIntent>($"Life gain — {SourceName(effect)}: {detail}", [effect]));
            })
            .OrderByDescending(option => option.Best).Select(option => option.Choice).ToArray();
    }

    private struct LifeGainTerms()
    {
        private int _factor = 1;
        private int _bonus;
        private bool _stop;
        private bool _lose;

        internal void Add(LifeGainReplacement effect)
        {
            switch (effect.Change)
            {
                case LifeGainChange.Multiply: _factor = LifeGainReplacement.Bounded((long)_factor * effect.Number); break;
                case LifeGainChange.Add: _bonus = LifeGainReplacement.Bounded((long)_bonus + effect.Number); break;
                case LifeGainChange.GainNone: _stop = true; break;
                case LifeGainChange.LoseInstead: _lose = true; break;
            }
        }

        internal readonly (int Min, int Max) Range(int amount)
        {
            var biggest = LifeGainReplacement.Bounded(((long)amount + _bonus) * _factor);
            if (_lose) return (-biggest, _stop ? 0 : -amount);
            if (_stop) return (0, 0);
            return (LifeGainReplacement.Bounded((long)amount * _factor + _bonus), biggest);
        }
    }
}
