using System.Globalization;
using System.Text.RegularExpressions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Costs;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Spells;

namespace Majik.Core.Players.Agents;

/// <summary>
/// What a sacrifice buys, in <see cref="SacrificeTradePolicy.Value"/> points: the one reader of the effect for
/// <see cref="CreatureSacrificeActivationPolicy"/>. It reads the ability's definition where one says it, else the
/// printed line (CR 602.1a "[Cost]: [Effect]") or the spell's text. Null when nothing in it is read.
/// </summary>
public static class SacrificeGain
{
    /// <summary>The gain that ends the game, or takes an opponent out of it.</summary>
    public const int Win = 1_000_000;

    /// <summary>A land searched for: a little more than the one a cost takes, as it is the one wanted.</summary>
    private const int LandFound = 9;

    private const string Number = @"(a|an|one|two|three|four|five|six|seven|ten|\d+)";

    private static readonly Regex Draw = Rx(@"\bdraws?\s+" + Number + @"\s+cards?\b");
    private static readonly Regex DamageAny = Rx(@"(\d+)\s+damage\s+to\s+(any target|target creature|target player|target attacking|target blocking|itself)");
    private static readonly Regex DamageOpponents = Rx(@"(\d+)\s+damage\s+to\s+each\s+opponent");
    private static readonly Regex LoseLife = Rx(@"\b(?:(each opponent)|target player|target opponent|target players each)\s+loses?\s+(\d+)\s+life\b");
    private static readonly Regex Edict = Rx(@"\bsacrifices?\s+a\s+creature\b");
    private static readonly Regex Remove = Rx(@"\b(?:destroy|exile|return)\s+(?:up to one )?target\s+((?:(?:nonland|attacking|blocking|tapped)\s+)?(?:creature|artifact|enchantment|land|planeswalker|permanent)(?:(?:,\s*|\s+or\s+|,\s*or\s+)(?:creature|artifact|enchantment|land|planeswalker))*)");
    private static readonly Regex Reanimate = Rx(@"\breturns?\s+(?<what>[^.]*?)\s+from\s+your\s+graveyard\b");
    private static readonly Regex MinusCounter = Rx(@"-1/-1\s+counter\s+on\s+(up\s+to\s+one\s+)?target\s+creature");
    private static readonly Regex SelfCounter = Rx(@"(?<n>a|one|two|three)\s+\+1/\+1\s+counters?\s+on\s+(it|itself|self|this creature|this vehicle|this artifact|~)(?!\w)");
    private static readonly Regex EachCounter = Rx(@"(?<n>a|one|two)\s+\+1/\+1\s+counters?\s+on\s+each\s+(?<kind>\w+)\s+you\s+control");
    private static readonly Regex PowerToOpponents = Rx(@"damage equal to the sacrificed creature's power to each opponent");
    private static readonly Regex DrawPower = Rx(@"draw cards equal to the sacrificed creature's power");
    private static readonly Regex TargetCounter = Rx(@"(?<n>a|one|two|three)\s+\+1/\+1\s+counters?\s+on\s+target\b");
    private static readonly Regex Pump = Rx(@"\bgets?\s+\+(?<p>\d+)/\+(?<t>\d+)\b[^.]*until end of turn");
    private static readonly Regex Keyword = Rx(@"\bgains?\s+(flying|trample|first strike|double strike|deathtouch|lifelink|haste|vigilance|menace|fear|intimidate|reach|shadow|hexproof|shroud|indestructible)\b");
    private static readonly Regex Protect = Rx(@"\b(indestructible|regenerates?|hexproof)\b");
    private static readonly Regex Tokens = Rx(@"\bcreates?\s+" + Number + @"\s+(?:tapped\s+)?(\d+)/(\d+)\b");
    private static readonly Regex ResourceToken = Rx(@"\bcreates?\s+" + Number + @"\s+(?:tapped\s+)?(treasure|clue|food|blood|map)\s+tokens?\b");
    private static readonly Regex Scry = Rx(@"\bscry\s+(\d+)\b");
    private static readonly Regex GainLife = Rx(@"\bgains?\s+(\d+)\s+life\b");
    private static readonly Regex SearchLand = Rx(@"search your library for (up to two )?[^.]*\bland cards?\b");
    private static readonly Regex SearchCreature = Rx(@"search your library for [^.]*\bcreature card");
    private static readonly Regex Search = Rx(@"search (your )?library|\btutor\b");
    private static readonly Regex UpgradeBy = Rx(@"(?:equal to (\d+) plus|X is (\d+) plus)");
    private static readonly Regex CounterSpell = Rx(@"\bcounter target\b");
    private static readonly Regex CannotBlock = Rx(@"can't block this turn");
    private static readonly Regex ExileGraveyards = Rx(@"exile all (cards from all )?graveyards");

    private static Regex Rx(string pattern) =>
        new(pattern, RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>What the ability buys with the first of <paramref name="eligible"/> (the order it would give
    /// them up in). <see cref="int.MinValue"/>: activating would lose (a draw beyond the library).</summary>
    public static int? OfAbility(IActivatedAbility ability, ISacrificeChoiceCost cost, Player self,
        IReadOnlyList<Player> players, IReadOnlyList<Permanent> eligible)
    {
        if (ability is not ActivatedAbility concrete || ability.Source is not ICard source) return null;
        var fodder = eligible[0];
        if (concrete.Definition is ActivatedAbilityDef definition)
        {
            if (definition.Effect is EffectDef.Sequence
                {
                    Steps: [EffectDef.Draw { Count: QuantityDef.SacrificedPower }, EffectDef.Discard discard]
                })
            {
                var draws = Math.Max(0, fodder.GetEffectivePower());
                if (draws > self.Zones.Library.Count) return int.MinValue;
                var discards = Math.Min(discard.Count, self.Zones.Hand.Count + draws);
                return CreatureSacrificeActivationPolicy.PointsPerCard * (draws - discards);
            }

            // One fixed draw or life gain. A draw from an empty library loses the game (CR 704.5b).
            if (definition.Effect is EffectDef.Draw { Count: QuantityDef.Fixed cards })
                return cards.Value > self.Zones.Library.Count
                    ? int.MinValue
                    : CreatureSacrificeActivationPolicy.PointsPerCard * cards.Value;
            if (definition.Effect is EffectDef.GainLife { Amount: QuantityDef.Fixed gained }) return gained.Value;

            if (definition.Effect is EffectDef.PutCounters put
                && put.Counter == CounterType.PlusOnePlusOne
                && Recipients(put.Who, source, self, fodder) is { } recipients)
                return CreatureSacrificeActivationPolicy.CounterBonus * put.Count * recipients;
        }

        // How many times in a row it could be paid: more than once only when nothing else is spent.
        var repeatable = !ability.Costs.OfType<AdditionalCost>().Any(c => c.CostType == AdditionalCostType.Tap)
            && !ability.Costs.OfType<ManaCostCost>().Any(m => m.Cost.CheapestTotal > 0);
        var times = repeatable
            ? eligible.Count(p => !(p.IsAttacking() && !p.IsBlocked())) / cost.SacrificeCount
            : 1;
        var described = string.Join(" ", concrete.Effects.Select(e => e.Description));
        var line = PrintedEffect(source, (cost as ICost)?.Description ?? (cost as IAdditionalCost)?.Description);
        return Read(line ?? described, source, self, players, fodder, times)
            ?? (line is null ? null : Read(described, source, self, players, fodder, times));
    }

    /// <summary>What the spell <paramref name="card"/> buys, its sacrifice sentence aside.</summary>
    public static int? OfSpell(ICard card, Player self, IReadOnlyList<Player> players, Permanent fodder)
    {
        var text = string.Join(" ", SacrificeSituation.OracleOf(card)
            .Split('\n', '.')
            .Where(s => !s.Contains("additional cost", StringComparison.OrdinalIgnoreCase)
                && !s.Contains("rather than pay", StringComparison.OrdinalIgnoreCase)
                && !s.Contains("Flashback", StringComparison.OrdinalIgnoreCase))
            .Select(s => s.Trim() + "."));
        return Read(text, card, self, players, fodder, times: 1);
    }

    // CR 602.1a — the effect of the printed "[Cost]: [Effect]" line whose cost sacrifices what this one does.
    private static string? PrintedEffect(ICard source, string? costWords)
    {
        string? only = null;
        var lines = 0;
        foreach (var line in SacrificeSituation.OracleOf(source).Split('\n'))
        {
            var colon = line.IndexOf(": ", StringComparison.Ordinal);
            if (colon <= 0) continue;
            var cost = line[..colon];
            if (!cost.Contains("acrifice", StringComparison.OrdinalIgnoreCase)) continue;
            if (costWords is { Length: > 0 } && cost.Contains(costWords, StringComparison.OrdinalIgnoreCase))
                return line[(colon + 2)..];
            only = line[(colon + 2)..];
            lines++;
        }
        return lines == 1 ? only : null;
    }

    private static int? Read(string effect, ICard source, Player self, IReadOnlyList<Player> players,
        Permanent fodder, int times)
    {
        var text = string.IsNullOrEmpty(source.Name)
            ? effect
            : effect.Replace("on " + source.Name, "on ~", StringComparison.OrdinalIgnoreCase);
        var opponents = players.Where(p => !ReferenceEquals(p, self) && !p.HasLost).ToList();
        var board = opponents.SelectMany(p => p.Zones.Battlefield.GetCards()).OfType<Permanent>().ToList();
        var total = 0;
        var read = false;
        void Add(int points)
        {
            read = true;
            total = points >= Win || total >= Win ? Win : total + points;
        }

        int BestKill(int amount) => board
            // CR 613.1d: what is a creature now (an animated land too), at its current toughness.
            .Where(c => c.IsEffectivelyCreature() && c.GetEffectiveToughness() - c.MarkedDamage <= amount)
            .Select(c => SacrificeTradePolicy.Value(c))
            .DefaultIfEmpty(0)
            .Max();

        if (Draw.Match(text) is { Success: true } d)
            Add(CreatureSacrificeActivationPolicy.PointsPerCard * Count(d.Groups[1].Value));
        if (MinusCounter.IsMatch(text)) Add(BestKill(1));
        if (DamageAny.Match(text) is { Success: true } dmg)
        {
            var n = Count(dmg.Groups[1].Value);
            var toPlayer = dmg.Groups[2].Value.Contains("any", StringComparison.OrdinalIgnoreCase)
                || dmg.Groups[2].Value.Contains("player", StringComparison.OrdinalIgnoreCase);
            Add(toPlayer && opponents.Any(o => o.LifeTotal <= n * times)
                ? Win
                : Math.Max(BestKill(n), toPlayer ? n : 0));
        }
        if (DamageOpponents.Match(text) is { Success: true } all)
        {
            var n = Count(all.Groups[1].Value);
            Add(opponents.All(o => o.LifeTotal <= n * times) ? Win : n * opponents.Count);
        }
        if (LoseLife.Match(text) is { Success: true } lose)
        {
            var n = Count(lose.Groups[2].Value);
            var every = lose.Groups[1].Success;
            var kills = every
                ? opponents.All(o => o.LifeTotal <= n * times)
                : opponents.Any(o => o.LifeTotal <= n * times);
            Add(kills ? Win : every ? n * opponents.Count : n);
        }
        if (Edict.IsMatch(text) && !text.Contains("you sacrifice", StringComparison.OrdinalIgnoreCase))
            Add(board.Where(c => c.IsEffectivelyCreature()).Select(c => SacrificeTradePolicy.Value(c)).DefaultIfEmpty(0).Min());
        // Only an opponent's permanent is worth removing: with none, nothing is bought.
        if (Remove.Match(text) is { Success: true } remove)
            Add(board.Where(c => IsOfKind(c, remove.Groups[1].Value)).Select(c => SacrificeTradePolicy.Value(c))
                .DefaultIfEmpty(0).Max());
        if (Reanimate.Match(text) is { Success: true } back)
            Add(back.Groups["what"].Value.Contains(source.Name ?? "~", StringComparison.OrdinalIgnoreCase)
                || back.Groups["what"].Value.Contains("this card", StringComparison.OrdinalIgnoreCase)
                ? CreatureSacrificeActivationPolicy.PointsPerCard + SacrificeTradePolicy.CardValue(source)
                : self.Zones.Graveyard.GetCards().Where(c => !ReferenceEquals(c, source))
                    .Select(SacrificeTradePolicy.CardValue).DefaultIfEmpty(0).Max());
        if (SelfCounter.Match(text) is { Success: true } own)
            Add(ReferenceEquals(source, fodder) ? 0 : CreatureSacrificeActivationPolicy.CounterBonus * Count(own.Groups["n"].Value));
        if (TargetCounter.Match(text) is { Success: true } aimed)
            Add(self.Zones.Battlefield.GetCards().OfType<Permanent>()
                    .Any(p => p.IsEffectivelyCreature() && !ReferenceEquals(p, fodder))
                ? CreatureSacrificeActivationPolicy.CounterBonus * Count(aimed.Groups["n"].Value)
                : 0);
        if (EachCounter.Match(text) is { Success: true } each)
        {
            var kind = each.Groups["kind"].Value;
            var subtype = Enum.TryParse<CardSubtype>(kind, ignoreCase: true, out var parsed) ? parsed : (CardSubtype?)null;
            Add(CreatureSacrificeActivationPolicy.CounterBonus * Count(each.Groups["n"].Value)
                * self.Zones.Battlefield.GetCards().OfType<Permanent>().Count(p => !ReferenceEquals(p, fodder)
                    && (subtype is { } s ? CurrentTypes.HasSubtype(p, s) : p.IsEffectivelyCreature())));
        }
        var thrown = Math.Max(0, fodder.GetEffectivePower());
        if (PowerToOpponents.IsMatch(text))
            Add(opponents.All(o => o.LifeTotal <= thrown) ? Win : thrown * opponents.Count);
        if (DrawPower.IsMatch(text)) Add(CreatureSacrificeActivationPolicy.PointsPerCard * thrown);
        var pump = Pump.Match(text);
        if (pump.Success)
            Add(PumpGain(source, text, self, Count(pump.Groups["p"].Value), Count(pump.Groups["t"].Value), times));
        if (Keyword.IsMatch(text) && !pump.Success) Add(0);
        if (Protect.IsMatch(text))
            Add(source is Permanent saved && !ReferenceEquals(saved, fodder) && SacrificeSituation.IsDoomed(saved)
                ? SacrificeTradePolicy.GiveUpValue(saved)
                : 0);
        if (Tokens.Match(text) is { Success: true } made)
            Add(Count(made.Groups[1].Value) * (Count(made.Groups[2].Value) + Count(made.Groups[3].Value)));
        if (ResourceToken.Match(text) is { Success: true } resource)
            Add(Count(resource.Groups[1].Value) * 2);
        if (Scry.Match(text) is { Success: true } scry) Add(Count(scry.Groups[1].Value));
        if (GainLife.Match(text) is { Success: true } life) Add(Count(life.Groups[1].Value));
        if (SearchLand.Match(text) is { Success: true } lands)
            Add((lands.Groups[1].Success ? 2 : 1) * LandFound);
        else if (SearchCreature.IsMatch(text) && UpgradeBy.Match(text) is { Success: true } up)
            Add(SacrificeTradePolicy.GiveUpValue(fodder) + CreatureSacrificeActivationPolicy.PointsPerCard);
        else if (Search.IsMatch(text))
            Add(SacrificeTradePolicy.GiveUpValue(fodder) + 1);
        if (CounterSpell.IsMatch(text)) Add(BestOpposingSpell(self));
        if (CannotBlock.IsMatch(text))
            Add(self.Game?.Combat is { BlockersDeclared: false } fight && fight.AttackingCreatures().Count > 0
                ? CreatureSacrificeActivationPolicy.PointsPerCard
                : 0);
        if (ExileGraveyards.IsMatch(text)) Add(CreatureSacrificeActivationPolicy.PointsPerCard * 2);
        return read ? total : null;
    }

    private static int BestOpposingSpell(Player self) =>
        self.Game is not { } game
            ? 0
            : game.Services.Stack.GetAll().OfType<ISpell>()
                .Where(s => !ReferenceEquals(s.Controller, self))
                .Select(s => SacrificeTradePolicy.CardValue(s.Card) + CreatureSacrificeActivationPolicy.PointsPerCard)
                .DefaultIfEmpty(0)
                .Max();

    /// <summary>
    /// A pump or a granted keyword until end of turn is worth only what it changes in this combat, once blocks
    /// are known (CR 509): damage that gets through (winning when it is enough), a creature it then kills, or one
    /// it then keeps. Outside that it buys nothing.
    /// </summary>
    private static int PumpGain(ICard source, string text, Player self, int power, int toughness, int times)
    {
        if (self.Game?.Combat is not { BlockersDeclared: true, CombatDamageDealt: false } combat) return 0;
        var mine = !text.TrimStart().StartsWith("target", StringComparison.OrdinalIgnoreCase)
            && source is Permanent itself && itself.IsEffectivelyCreature()
            ? new List<Permanent> { itself }
            : self.Zones.Battlefield.GetCards().OfType<Permanent>().Where(p => combat.IsAttackingOrBlocking(p)).ToList();

        var best = 0;
        foreach (var creature in mine)
        {
            if (!combat.IsAttackingOrBlocking(creature)) continue;
            var now = Math.Max(0, creature.GetEffectivePower());
            var against = SacrificeSituation.Fighting(combat, creature);
            if (combat.IsAttacking(creature) && !combat.IsBlocked(creature))
            {
                if (combat.DefenderOf(creature) is Player defender)
                {
                    var through = combat.AttackingCreatures(defender)
                        .Where(a => !combat.IsBlocked(a))
                        .Sum(a => Math.Max(0, a.GetEffectivePower()));
                    if (through < defender.LifeTotal && through + power * times >= defender.LifeTotal) return Win;
                    if (through < defender.LifeTotal) best = Math.Max(best, power);
                }
                continue;
            }

            foreach (var other in against)
            {
                var needed = other.GetEffectiveToughness() - other.MarkedDamage;
                if (now < needed && now + power * times >= needed)
                    best = Math.Max(best, SacrificeTradePolicy.Value(other));
            }
            var incoming = against.Sum(a => Math.Max(0, a.GetEffectivePower()));
            var left = creature.GetEffectiveToughness() - creature.MarkedDamage;
            if (incoming >= left && incoming < left + toughness * times)
                best = Math.Max(best, SacrificeTradePolicy.GiveUpValue(creature));
        }
        return best;
    }

    private static bool IsOfKind(Permanent p, string kinds)
    {
        var land = CurrentTypes.HasType(p, CardType.Land);
        if (kinds.Contains("nonland", StringComparison.OrdinalIgnoreCase) && land) return false;
        bool Named(string word) => kinds.Contains(word, StringComparison.OrdinalIgnoreCase);
        return Named("permanent")
            || (Named("creature") && p.IsEffectivelyCreature())
            || (Named("artifact") && CurrentTypes.HasType(p, CardType.Artifact))
            || (Named("enchantment") && CurrentTypes.HasType(p, CardType.Enchantment))
            || (Named("planeswalker") && p.IsEffectivePlaneswalker())
            || (kinds.Contains("land", StringComparison.OrdinalIgnoreCase) && !Named("nonland") && land);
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
        "a" or "an" or "one" => 1,
        "two" => 2,
        "three" => 3,
        "four" => 4,
        "five" => 5,
        "six" => 6,
        "seven" => 7,
        "ten" => 10,
        var n => int.Parse(n, CultureInfo.InvariantCulture),
    };
}
