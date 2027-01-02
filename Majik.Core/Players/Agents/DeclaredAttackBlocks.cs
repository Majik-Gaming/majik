using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Effects;

namespace Majik.Core.Players.Agents;

/// <summary>What a watcher of the declaration changes about one attacker for this combat.</summary>
internal readonly record struct AttackChange(int Power, int Toughness, bool DoubleStrike = false, bool FirstStrike = false,
    bool Lifelink = false, bool Indestructible = false, bool Menace = false, bool Trample = false)
{
    public static AttackChange operator +(AttackChange a, AttackChange b) => new(a.Power + b.Power, a.Toughness + b.Toughness,
        a.DoubleStrike || b.DoubleStrike, a.FirstStrike || b.FirstStrike, a.Lifelink || b.Lifelink,
        a.Indestructible || b.Indestructible, a.Menace || b.Menace, a.Trample || b.Trample);
}

/// <summary>What one player's untapped creatures can do about the attackers sent there (CR 509.1, 510.1, 510.2).</summary>
internal sealed class DeclaredAttackBlocks(Player defender)
{
    private readonly (Permanent Creature, long? Capacity)[] _blockers =
        [.. BattlefieldGroupGatherer.ControlledBy(defender).OfType<Permanent>()
            .Where(blocker => !blocker.IsTapped && blocker.IsEffectivelyCreature() && !CombatAbilities.HasCantBlock(blocker))
            .Select(blocker => (blocker, blocker.ActiveEffects is { } layers ? layers.BlockingCapacity(blocker) : 1))];

    // The creatures that can block an attacker are the same in every attack that is compared.
    private readonly Dictionary<Permanent, int[]> _against = [];

    private sealed record Fighter(Permanent Creature, int Damage, int Toughness, AttackChange Change, int[] Against, int Needed)
    {
        internal bool DoubleStrike { get; } = Change.DoubleStrike || CombatAbilities.HasDoubleStrike(Creature);
        internal bool FirstStrike { get; } = Change.FirstStrike || CombatAbilities.HasFirstStrike(Creature);
        internal bool Lifelink { get; } = Change.Lifelink || CombatAbilities.HasLifelink(Creature);
        internal bool Indestructible { get; } = Change.Indestructible || CombatAbilities.HasIndestructible(Creature);
        internal bool Trample { get; } = CombatAbilities.HasTrample(Creature);
        internal int Open => Damage * (DoubleStrike ? 2 : 1);

        internal int Past(IEnumerable<Permanent> blockers) => Trample
            ? Math.Max(0, Open - blockers.Sum(blocker => CombatDamageAssignment.Lethal(Creature, blocker))) : 0;
    }

    internal IReadOnlyList<Permanent> Blockers => [.. _blockers.Select(blocker => blocker.Creature)];

    /// <summary>The worth of the attack when each creature blocks only where that is better for its controller, and
    /// whether the player loses however they block.</summary>
    internal (int Worth, bool Defeats) Estimate(IEnumerable<AttackerDeclaration> group,
        Dictionary<Permanent, AttackChange>? changes)
    {
        var fighters = group.Select(declaration => FighterOf(declaration.Attacker, changes?.GetValueOrDefault(declaration.Attacker) ?? default))
            .OrderByDescending(fighter => fighter.Open).ToList();
        return (WorthOf(fighters), Defeats(fighters));
    }

    private Fighter FighterOf(Permanent attacker, AttackChange change)
    {
        if (!_against.TryGetValue(attacker, out var against))
            _against.Add(attacker, against = [.. Enumerable.Range(0, _blockers.Length)
                .Where(i => BlockLegality.CanBlock(_blockers[i].Creature, attacker, null))]);
        var damage = attacker.ActiveEffects?.AssignsByToughness(attacker) == true
            ? attacker.GetEffectiveToughness() + change.Toughness : attacker.GetEffectivePower() + change.Power;
        return new(attacker, Math.Max(0, damage), attacker.GetEffectiveToughness() + change.Toughness, change, against,
            Math.Max(CombatDeclarationRules.MinBlockers(attacker), change.Menace ? 2 : 1));
    }

    private long[] Free() => [.. _blockers.Select(blocker => blocker.Capacity ?? long.MaxValue)];

    private static bool CanBeStopped(Fighter fighter, int blockers) =>
        blockers >= fighter.Needed
        && !(CombatDeclarationRules.MaxBlockers(fighter.Creature) is { } most && most < fighter.Needed);

    private int WorthOf(List<Fighter> fighters)
    {
        var free = Free();
        var worth = 0;
        foreach (var fighter in fighters)
        {
            if (fighter.Toughness <= 0)
            {
                worth -= SacrificeTradePolicy.GiveUpValue(fighter.Creature);
                continue;
            }
            var unblocked = Open(fighter);
            var open = unblocked.Through + (fighter.Lifelink ? unblocked.Dealt : 0) - unblocked.Exchange;
            var stops = fighter.Against.Where(i => free[i] > 0)
                .OrderByDescending(i => Blocked(fighter, [_blockers[i].Creature]).Exchange).Take(fighter.Needed).ToArray();
            if (CanBeStopped(fighter, stops.Length))
            {
                var result = Blocked(fighter, [.. stops.Select(i => _blockers[i].Creature)]);
                var blocked = result.Through + (fighter.Lifelink ? result.Dealt : 0) - result.Exchange;
                if (blocked < open)
                {
                    foreach (var i in stops) free[i]--;
                    worth += blocked;
                    continue;
                }
            }
            worth += open;
        }
        return worth;
    }

    // Life, poison and one commander's damage (CR 704.5a, 704.5c, 704.6c). The creature with the fewest attackers to
    // choose from blocks first, so that one with reach is kept for the attacker that flies.
    private bool Defeats(List<Fighter> fighters)
    {
        var free = Free();
        var choices = new int[_blockers.Length];
        foreach (var fighter in fighters)
            foreach (var i in fighter.Against) choices[i]++;
        var harm = new OpponentThreat.Harm();
        foreach (var fighter in fighters)
        {
            if (fighter.Toughness <= 0) continue;
            var through = Open(fighter).Through;
            var stops = fighter.Against.Where(i => free[i] > 0).OrderBy(i => choices[i]).Take(fighter.Needed).ToArray();
            if (CanBeStopped(fighter, stops.Length))
            {
                foreach (var i in stops) free[i]--;
                through = Forecasts(fighter)
                    ? Blocked(fighter, [.. stops.Select(i => _blockers[i].Creature)]).Through
                    : fighter.Past(stops.Select(i => _blockers[i].Creature));
            }
            if (OpponentThreat.CommanderKills(defender, fighter.Creature, through)) return true;
            harm += OpponentThreat.HarmOf(fighter.Creature, through);
        }
        return harm.Kills(defender);
    }

    private bool Forecasts(Fighter fighter) =>
        StandingDamageForecast.Active(defender) || DelayedCombatValue.MayMatter(defender)
            || BlockKeywordForecast.HasPrintedChanges(fighter.Creature);

    private (int Through, int Dealt, int Exchange) Open(Fighter fighter) =>
        StandingDamageForecast.Active(defender) || DelayedCombatValue.MayMatter(defender)
            ? Project(fighter, BlockPlan.None) : (fighter.Open, fighter.Open, 0);

    private (int Through, int Dealt, int Exchange) Blocked(Fighter fighter, Permanent[] blockers)
    {
        if (!Forecasts(fighter)) return (fighter.Past(blockers), fighter.Open, Exchange(fighter, blockers));
        var plan = new BlockPlan([.. blockers.Select(blocker => new BlockerDeclaration(blocker, fighter.Creature))]);
        return Project(fighter, plan);
    }

    private (int Through, int Dealt, int Exchange) Project(Fighter fighter, BlockPlan plan)
    {
        var attacker = fighter.Creature;
        var exchange = CombatExchangeForecast.Play(defender, [attacker], plan, attackChange: fighter.Change);
        var spent = exchange.Departures.Sum(creature => SacrificeTradePolicy.GiveUpValue(creature) * (creature.Controller == attacker.Controller ? 1 : -1));
        var through = 0;
        var dealt = 0;
        foreach (var hit in exchange.Hits)
        {
            if (hit.Source != attacker) continue;
            dealt += hit.Amount;
            if (hit.Recipient == defender) through += hit.Amount;
        }
        return (through, dealt, spent);
    }

    // The attacker's worth if it dies, less that of the blockers that die, over both combat damage steps (CR 510.4).
    private static int Exchange(Fighter fighter, Permanent[] blockers)
    {
        var standing = blockers.Select(blocker => (Creature: blocker,
            Left: BlockKeywordForecast.BlockerToughness(blocker, fighter.Creature) - blocker.MarkedDamage))
            .OrderBy(blocker => blocker.Left).ToList();
        var deathtouch = CombatAbilities.HasDeathtouch(fighter.Creature);
        var left = fighter.Toughness - fighter.Creature.MarkedDamage;
        var traded = 0;
        foreach (var early in (ReadOnlySpan<bool>)[true, false])
        {
            var dealt = fighter.DoubleStrike || fighter.FirstStrike == early ? fighter.Damage : 0;
            var taken = 0;
            var deadly = false;
            for (var i = standing.Count - 1; i >= 0; i--)
            {
                var blocker = standing[i].Creature;
                if (!CombatAbilities.HasDoubleStrike(blocker) && CombatAbilities.HasFirstStrike(blocker) != early) continue;
                var damage = BlockKeywordForecast.BlockerDamage(blocker, fighter.Creature);
                taken += damage;
                deadly |= damage > 0 && CombatAbilities.HasDeathtouch(blocker);
            }
            for (var i = 0; i < standing.Count && dealt > 0;)
            {
                var (blocker, toughness) = standing[i];
                var lethal = deathtouch ? 1 : Math.Max(1, toughness);
                var kills = dealt >= lethal && !CombatAbilities.HasIndestructible(blocker);
                if (kills)
                {
                    traded += SacrificeTradePolicy.GiveUpValue(blocker);
                    standing.RemoveAt(i);
                }
                else standing[i++] = (blocker, toughness - dealt);
                dealt -= lethal;
            }
            left -= taken;
            if ((deadly || taken > 0 && left <= 0) && !fighter.Indestructible)
                return SacrificeTradePolicy.GiveUpValue(fighter.Creature) - traded;
        }
        return -traded;
    }
}
