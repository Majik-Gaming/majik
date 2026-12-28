using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Effects;

namespace Majik.Core.Players.Agents;

/// <summary>Values visible rewards for grouped combat damage once per defending player and damage step (CR 510.2, 510.4, 603.2c).</summary>
public sealed class GroupedHitAttackValue
{
    private readonly Player _controller;
    private readonly List<(Permanent Source, TriggerDef When, double Value)> _rewards;

    private GroupedHitAttackValue(Player controller, List<(Permanent, TriggerDef, double)> rewards)
    {
        _controller = controller;
        _rewards = rewards;
    }

    /// <summary>Only current, visible abilities that supply a supported reward are considered.</summary>
    public static GroupedHitAttackValue? For(Player player)
    {
        if (player.Game?.Services.Triggers.CombatForecastTriggers is not { Count: > 0 } triggers) return null;
        List<(Permanent, TriggerDef, double)>? rewards = null;
        for (var i = 0; i < triggers.Count; i++)
        {
            var trigger = triggers[i];
            if (trigger.Definition is not
                {
                    If: null,
                    Effect: EffectDef.Instructions joined,
                    When: TriggerDef.YourCreaturesHitAPlayer or TriggerDef.YourCreatureSubtypeGroupHitsAPlayer,
                } frame || trigger.Source is not Permanent { IsPresentOnBattlefield: true } source
                || source.Controller != player || !trigger.IsActiveFace()
                || !source.EffectiveAbilities.Contains(trigger)) continue;
            var worth = Reward(joined);
            if (worth > 0) (rewards ??= []).Add((source, frame.When, worth));
        }
        return rewards is null ? null : new(player, rewards);
    }

    // Count only packages whose instructions are all understood here. Draw count and creature size are public.
    private static double Reward(EffectDef.Instructions joined)
    {
        var total = 0d;
        foreach (var step in joined.Steps)
        {
            var worth = step.OpenHitReward;
            if (worth <= 0) return 0;
            total += worth;
        }
        return total;
    }

    /// <summary>One defender's open hits, prepared once and reusable across attack subsets.</summary>
    public Forecast? Against(Player defender, IReadOnlyList<Permanent> eligible, AttackRequest? declaration = null)
    {
        List<(HashSet<Permanent>, double)>? batches = null;
        var defenders = declaration?.Defenders;
        foreach (var (source, when, value) in _rewards)
        {
            HashSet<Permanent>? early = null;
            HashSet<Permanent>? regular = null;
            var scope = new LiveScope(source, _controller, source.ActiveEffects);
            for (var i = 0; i < eligible.Count; i++)
            {
                var attacker = eligible[i];
                var qualifies = when switch
                {
                    TriggerDef.YourCreatureSubtypeGroupHitsAPlayer subtype => CurrentCharacteristics.HasSubtype(attacker, subtype.Subtype),
                    TriggerDef.YourCreaturesHitAPlayer group => LiveDefinition.Matches(group.Creatures, scope, attacker),
                    _ => false,
                };
                if (!qualifies || declaration is not null && !declaration.DefendersFor(attacker, defenders!).Contains(defender)
                    || !AttackRewardPolicy.CanHitPlayerUnblocked(attacker, defender)) continue;

                var doubleStrike = CombatAbilities.HasDoubleStrike(attacker);
                var firstStrike = CombatAbilities.HasFirstStrike(attacker);
                if (doubleStrike || firstStrike) (early ??= []).Add(attacker);
                if (doubleStrike || !firstStrike) (regular ??= []).Add(attacker);
            }

            if (early is not null) (batches ??= []).Add((early, value));
            if (regular is not null) (batches ??= []).Add((regular, value));
        }
        return batches is null ? null : new(batches);
    }

    public sealed class Forecast
    {
        private readonly List<(HashSet<Permanent> Attackers, double Value)> _batches;

        internal Forecast(List<(HashSet<Permanent>, double)> batches) => _batches = batches;

        /// <summary>Each projected damage step with any qualifying attacker contributes its reward once.</summary>
        public double Score(IReadOnlyList<Permanent> attackers)
        {
            var total = 0d;
            foreach (var (qualifying, value) in _batches)
            {
                for (var i = 0; i < attackers.Count; i++)
                {
                    if (!qualifying.Contains(attackers[i])) continue;
                    total += value;
                    break;
                }
            }
            return total;
        }
    }
}
