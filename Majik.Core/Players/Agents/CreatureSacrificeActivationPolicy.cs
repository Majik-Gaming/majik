using System.Globalization;
using System.Text.RegularExpressions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Costs;
using Majik.Core.Counters;
using Majik.Core.Definitions;

namespace Majik.Core.Players.Agents;

/// <summary>
/// #4145: the bots' one rule for an activated ability whose cost sacrifices
/// a creature the player chooses (CR 701.21a). Examples: Yawgmoth, Thran
/// Physician's "Pay 1 life, Sacrifice another creature: ...", Vampiric
/// Rites, Viscera Seer, Goblin Bombardment, Carrion Feeder. It weighs, in
/// <see cref="SacrificeTradePolicy.Value"/> points:
/// <list type="bullet">
///   <item>what is given up: the creature the bot would sacrifice
///   (<see cref="SacrificeTradePolicy.LeastValuableFirst{T}"/>), at its
///   <see cref="SacrificeTradePolicy.GiveUpValue"/>. A creature that returns
///   (undying without a +1/+1 counter, persist without a -1/-1 counter;
///   CR 702.93a, 702.79a) gives up nothing and comes back with a counter;</item>
///   <item>the life paid (1 point a life), never paid below
///   <see cref="LifeFloor"/>;</item>
///   <item>what the effect gains, read from its definition or description: a card drawn
///   (<see cref="PointsPerCard"/>), a -1/-1 counter or damage that kills an
///   opposing creature (that creature's <see cref="SacrificeTradePolicy.Value"/>),
///   scry, life gained or an opponent's life lost, a +1/+1 counter.</item>
/// </list>
/// An ability whose effect it cannot read is not judged here (null), and the
/// bot's generic projection scores it.
/// </summary>
public static class CreatureSacrificeActivationPolicy
{
    /// <summary>What a card drawn is worth: about an average two-mana card.</summary>
    public const int PointsPerCard = 4;

    /// <summary>The bot pays no life that would take it below this.</summary>
    public const int LifeFloor = 5;

    /// <summary>What a counter adds: one power and one toughness.</summary>
    private const int CounterBonus = 2;

    private static readonly Regex Draw = Rx(@"\bdraws?\s+(a|one|two|three|\d+)\s+cards?\b");
    private static readonly Regex MinusCounterOnTarget = Rx(@"-1/-1\s+counter\s+on\s+(up\s+to\s+one\s+)?target\s+creature");
    private static readonly Regex DamageAnyTarget = Rx(@"(\d+)\s+damage\s+to\s+any\s+target");
    private static readonly Regex Scry = Rx(@"\bscry\s+(\d+)\b");
    private static readonly Regex GainLife = Rx(@"\bgains?\s+(\d+)\s+life\b");
    private static readonly Regex OpponentLosesLife = Rx(@"\b(target player|each opponent|target opponent)\s+loses\s+(\d+)\s+life\b");
    private static readonly Regex PlusCounterOnSelf = Rx(@"\+1/\+1\s+counter\s+on\s+(it|itself|self|this creature)\b");

    private static Regex Rx(string pattern) =>
        new(pattern, RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>The cost of <paramref name="ability"/> that sacrifices a
    /// creature <paramref name="self"/> chooses, or null. For a fixed number of cards or life and for +1/+1 counters it is
    /// any permanent the player chooses: a creature beside an artifact that also pays ("another creature or artifact"), a
    /// planeswalker or a land is weighed by the same measure.</summary>
    public static ISacrificeChoiceCost? CreatureCost(IActivatedAbility ability, Player self) =>
        ability.Costs.OfType<ISacrificeChoiceCost>()
            .FirstOrDefault(c => c.EligiblePermanents(self) is { Count: > 0 } eligible
                // With fewer than the cost asks for, nothing can be given up.
                && eligible.Count >= c.SacrificeCount
                && (FixedGain(ability) is not null || CounterPlacement(ability) is not null
                    || eligible.All(p => p.IsEffectivelyCreature())));

    /// <summary>The cards and life of an ability whose definition is one fixed draw or life gain, or null.</summary>
    private static (int Cards, int Life)? FixedGain(IActivatedAbility ability) =>
        (ability as ActivatedAbility)?.Definition is not ActivatedAbilityDef frame ? null
        : frame.Effect is EffectDef.Draw { Count: QuantityDef.Fixed cards } ? (cards.Value, 0)
        : frame.Effect is EffectDef.GainLife { Amount: QuantityDef.Fixed life } ? (0, life.Value)
        : null;

    /// <summary>The +1/+1 counters the ability's definition puts, or null.</summary>
    private static EffectDef.PutCounters? CounterPlacement(IActivatedAbility ability) =>
        ability is ActivatedAbility { Definition: ActivatedAbilityDef { Effect: EffectDef.PutCounters put } }
            && put.Counter == CounterType.PlusOnePlusOne ? put : null;

    /// <summary>The creature the bot would sacrifice: the one its sacrifice
    /// choice puts first.</summary>
    public static Permanent? Fodder(IActivatedAbility ability, Player self) =>
        CreatureCost(ability, self) is { } cost
            ? SacrificeTradePolicy.LeastValuableFirst(cost.EligiblePermanents(self), ability.Source).FirstOrDefault()
            : null;

    /// <summary>A creature that returns to the battlefield when it dies:
    /// undying without a +1/+1 counter, persist without a -1/-1 counter.</summary>
    public static bool ReturnsWhenItDies(Permanent p) =>
        // CR 111.8 — a token that has left the battlefield cannot come back.
        !p.IsToken
        && ((CombatAbilities.HasKeyword(p, "Undying") && p.Counters.Count(CounterType.PlusOnePlusOne) == 0)
        || (CombatAbilities.HasKeyword(p, "Persist") && p.Counters.Count(CounterType.MinusOneMinusOne) == 0));

    /// <summary>
    /// Whether <paramref name="self"/> should activate <paramref name="ability"/>
    /// now. Null when its cost sacrifices no creature or its effect cannot be
    /// read (not judged here).
    /// </summary>
    public static bool? WorthActivating(IActivatedAbility ability, Player self, IReadOnlyList<Player> players) =>
        Net(ability, self, players) is { } net ? net > 0 : null;

    /// <summary>The trade's net worth in <see cref="SacrificeTradePolicy.Value"/>
    /// points (see the class summary), or null when it is not judged here.
    /// A payment below the life floor or a draw beyond the library is valued at <see cref="int.MinValue"/>.</summary>
    public static int? Net(IActivatedAbility ability, Player self, IReadOnlyList<Player> players)
    {
        ArgumentNullException.ThrowIfNull(ability);
        ArgumentNullException.ThrowIfNull(self);
        ArgumentNullException.ThrowIfNull(players);
        if (Fodder(ability, self) is not { } fodder) return null;
        if (Gain(ability, self, players, fodder) is not { } gain) return null;
        if (gain == int.MinValue) return gain;
        var life = ability.Costs.OfType<AdditionalCost>()
            .Where(c => c.CostType == AdditionalCostType.PayLife)
            .Sum(c => LifeOf(c.Description));
        if (life > 0 && self.LifeTotal - life < LifeFloor) return int.MinValue;
        var givenUp = ReturnsWhenItDies(fodder) ? -CounterBonus : SacrificeTradePolicy.GiveUpValue(fodder);
        return gain - life - givenUp;
    }

    /// <summary>What the ability's effects gain, in points; null when one of
    /// them is not read.</summary>
    private static int? Gain(IActivatedAbility ability, Player self, IReadOnlyList<Player> players, Permanent fodder)
    {
        if (ability is not ActivatedAbility concrete || concrete.Effects.Count == 0) return null;
        if (concrete.Definition is ActivatedAbilityDef
            {
                Effect: EffectDef.Sequence
                {
                    Steps: [EffectDef.Draw { Count: QuantityDef.SacrificedPower }, EffectDef.Discard discard]
                }
            })
        {
            var draws = Math.Max(0, fodder.GetEffectivePower());
            if (draws > self.Zones.Library.Count) return int.MinValue;
            var discards = Math.Min(discard.Count, self.Zones.Hand.Count + draws);
            return PointsPerCard * (draws - discards);
        }

        if (FixedGain(ability) is { } gain)
            // A draw from an empty library loses the game (CR 704.5b).
            return gain.Cards > self.Zones.Library.Count ? int.MinValue : PointsPerCard * gain.Cards + gain.Life;

        if (CounterPlacement(ability) is { } put
            && Recipients(put.Who, ability.Source, self, fodder) is { } recipients)
            return CounterBonus * put.Count * recipients;

        var opposing = players.Where(p => !ReferenceEquals(p, self))
            .SelectMany(p => p.Zones.Battlefield.GetCards()).OfType<Permanent>()
            // CR 613.1d: what is a creature now (an animated land too), at its current toughness.
            .Where(p => p.IsEffectivelyCreature()).ToList();
        int BestKill(int amount) => opposing
            .Where(c => c.GetEffectiveToughness() - c.MarkedDamage <= amount)
            .Select(c => SacrificeTradePolicy.Value(c))
            .DefaultIfEmpty(0)
            .Max();

        var total = 0;
        foreach (var effect in concrete.Effects)
        {
            var text = effect.Description ?? "";
            var read = false;
            if (Draw.Match(text) is { Success: true } d) { total += PointsPerCard * Count(d.Groups[1].Value); read = true; }
            if (MinusCounterOnTarget.IsMatch(text)) { total += BestKill(1); read = true; }
            if (DamageAnyTarget.Match(text) is { Success: true } dmg)
            {
                var n = Count(dmg.Groups[1].Value);
                total += Math.Max(BestKill(n), n);
                read = true;
            }
            if (Scry.Match(text) is { Success: true } s) { total += Count(s.Groups[1].Value); read = true; }
            if (GainLife.Match(text) is { Success: true } g) { total += Count(g.Groups[1].Value); read = true; }
            if (OpponentLosesLife.Match(text) is { Success: true } l) { total += Count(l.Groups[2].Value); read = true; }
            if (PlusCounterOnSelf.IsMatch(text)
                || (ability.Source is ICard source
                    && text.Contains("+1/+1 counter on " + source.Name, StringComparison.OrdinalIgnoreCase)))
            {
                total += CounterBonus;
                read = true;
            }
            if (!read) return null;
        }
        return total;
    }

    /// <summary>How many of <paramref name="self"/>'s permanents would get the counters once
    /// <paramref name="fodder"/> is gone; null for a recipient the policy does not read.</summary>
    private static int? Recipients(Affected who, object? source, Player self, Permanent fodder)
    {
        var left = self.Zones.Battlefield.GetCards().OfType<Permanent>().Where(p => !ReferenceEquals(p, fodder));
        if (who is Affected.ThisObject) return ReferenceEquals(source, fodder) ? 0 : 1;
        if (who is Affected.Each each) return left.Count(p => each.Includes(p, self));
        if (who is Affected.Target) return left.Any(p => p.IsEffectivelyCreature()) ? 1 : 0;
        return null;
    }

    private static int Count(string word) => word.ToLowerInvariant() switch
    {
        "a" or "one" => 1,
        "two" => 2,
        "three" => 3,
        var n => int.Parse(n, CultureInfo.InvariantCulture),
    };

    private static int LifeOf(string? description) =>
        Regex.Match(description ?? "", @"\d+") is { Success: true } m
            ? int.Parse(m.Value, CultureInfo.InvariantCulture)
            : 1;
}
