using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Effects;

namespace Majik.Core.Players.Agents;

/// <summary>Values visible rewards for grouped combat damage once per defending player and damage step (CR 510.2, 510.4, 603.2c).</summary>
public sealed class GroupedHitAttackValue
{
    private readonly Player _controller;
    private readonly List<(Permanent Source, TriggeredAbilityDef Frame)> _rewards;

    private GroupedHitAttackValue(Player controller, List<(Permanent, TriggeredAbilityDef)> rewards)
    {
        _controller = controller;
        _rewards = rewards;
    }

    /// <summary>Only current, visible abilities that supply a supported reward are considered.</summary>
    public static GroupedHitAttackValue? For(Player player)
    {
        if (player.Game?.Services.Triggers is not { } manager) return null;
        var triggers = manager.CombatForecastTriggers;
        List<(Permanent, TriggeredAbilityDef)>? rewards = null;
        for (var i = 0; i < triggers.Count; i++)
            if (triggers[i].Definition?.When is TriggerDef.YourCreaturesHitAPlayer or TriggerDef.YourCreatureSubtypeGroupHitsAPlayer)
                Add(triggers[i]);
        if (manager.HasWatchedPlayerHits)
            foreach (var trigger in manager.DamageWatchesOf(null))
                if (trigger.Definition?.When is TriggerDef.WatchedDamage
                    { By: { Kind: DamageSubjectKind.Permanent, Whose: TriggerPlayer.You }, To.Kind: DamageSubjectKind.Player,
                        Frequency: DamageFrequency.Recipient, Kind: not DealtDamage.Noncombat, Receiving: false, Minimum: 1 })
                    Add(trigger);
        return rewards is null ? null : new(player, rewards);

        void Add(TriggeredAbility trigger)
        {
            if (trigger.Definition is not { If: null } frame
                || trigger.Source is not Permanent { IsPresentOnBattlefield: true } source
                || source.Controller != player || !trigger.IsActiveFace()
                || !source.EffectiveAbilities.Contains(trigger)) return;
            (rewards ??= []).Add((source, frame));
        }
    }

    /// <summary>One defender's projected hits, prepared once and reusable across attack subsets.</summary>
    public Forecast? Against(Player defender, IReadOnlyList<Permanent> eligible, AttackRequest? declaration = null)
    {
        List<Batch>? batches = null;
        var defenders = declaration?.Defenders;
        var attackers = eligible.Where(attacker =>
            (declaration is null || declaration.DefendersFor(attacker, defenders!).Contains(defender))
            && AttackRewardPolicy.CanDealCombatDamage(attacker, defender)).ToArray();
        if (attackers.Length == 0) return null;

        BlockBoard? blocks = null;
        foreach (var (source, frame) in _rewards)
        {
            List<Permanent>? early = null;
            List<Permanent>? regular = null;
            var scope = new LiveScope(source, _controller, source.ActiveEffects);
            foreach (var attacker in attackers)
            {
                WatchedSubjectMatches dealers = default;
                WatchedSubjectMatches recipients = default;
                var qualifies = frame.When switch
                {
                    TriggerDef.YourCreatureSubtypeGroupHitsAPlayer subtype => Triggers.IsDamagedSeat(subtype.To, _controller, defender)
                        && CurrentCharacteristics.HasSubtype(attacker, subtype.Subtype),
                    TriggerDef.YourCreaturesHitAPlayer group => Triggers.IsDamagedSeat(group.To, _controller, defender)
                        && LiveDefinition.Matches(group.Creatures, scope, attacker),
                    TriggerDef.WatchedDamage group => group.Matches(
                        WatchedDamageHit.Of(defender, attacker, null, attacker.CombatDamagePower(), combat: true),
                        source, _controller, ref dealers, ref recipients),
                    _ => false,
                };
                if (!qualifies) continue;

                var doubleStrike = CombatAbilities.HasDoubleStrike(attacker);
                var firstStrike = CombatAbilities.HasFirstStrike(attacker);
                if (doubleStrike || firstStrike) (early ??= []).Add(attacker);
                if (doubleStrike || !firstStrike) (regular ??= []).Add(attacker);
            }

            var first = early?[0] ?? regular?[0];
            if (first is null) continue;
            // A group's damage depends on the blocks this reward is scored over, so there is no number to give.
            var value = CombatHitValue.Value(frame, _controller, _controller, first, defender, source, damage: null) / 2d;
            if (value == 0) continue;
            if (early is not null) (batches ??= []).Add(new(early, Options(), value));
            if (regular is not null) (batches ??= []).Add(new(regular, Options(), value));
        }
        return batches is null ? null : new(batches);

        List<BlockBoard.Option> Options() => (blocks ??= new BlockBoard(attackers,
            BattlefieldGroupGatherer.ControlledBy(defender).OfType<Permanent>().ToArray(),
            declaration?.Effects, taxed: null, defender: defender)).Options;
    }

    // The sum of possible slots is an upper bound on how many blocks the defender can assign to this batch.
    internal sealed class Batch
    {
        private readonly Dictionary<Permanent, int> _minimums;
        private readonly long _capacity;

        internal Batch(IReadOnlyList<Permanent> attackers, IReadOnlyList<BlockBoard.Option> options, double value)
        {
            Value = value;
            var legalBlockers = attackers.ToDictionary(attacker => attacker, _ => 0);
            foreach (var option in options)
            {
                var reachable = 0;
                foreach (var attacker in option.Attackers)
                {
                    if (!legalBlockers.TryGetValue(attacker, out var count)) continue;
                    legalBlockers[attacker] = count + 1;
                    reachable++;
                }
                _capacity += Math.Min(option.Capacity, reachable);
            }
            _minimums = new(attackers.Count);
            foreach (var attacker in attackers)
            {
                var minimum = CombatDeclarationRules.MinBlockers(attacker);
                _minimums.Add(attacker, legalBlockers[attacker] < minimum ? 0 : minimum);
            }
        }

        internal double Value { get; }

        internal bool GetsThrough(IReadOnlyList<Permanent> attackers)
        {
            var remaining = _capacity;
            for (var i = 0; i < attackers.Count; i++)
            {
                if (!_minimums.TryGetValue(attackers[i], out var minimum)) continue;
                remaining -= minimum;
                if (minimum == 0 || remaining < 0) return true;
            }
            return false;
        }
    }

    public sealed class Forecast
    {
        private readonly List<Batch> _batches;

        internal Forecast(List<Batch> batches) => _batches = batches;

        /// <summary>Each batch with at least one projected hit contributes its reward once.</summary>
        public double Score(IReadOnlyList<Permanent> attackers)
        {
            var total = 0d;
            foreach (var batch in _batches)
                if (batch.GetsThrough(attackers)) total += batch.Value;
            return total;
        }
    }
}
