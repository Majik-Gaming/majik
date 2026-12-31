using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Definitions;

namespace Majik.Core.Players.Agents;

/// <summary>One registry pass per declaration and one projection per legal assignment the bot considers.</summary>
internal sealed class WatchedCombatForecast(
    Player actor, IReadOnlyList<(TriggeredAbility Trigger, CombatForecastRule Rule)> entries)
{
    private readonly Dictionary<(Permanent, object), CombatForecastTally> _assignments = [];

    internal static WatchedCombatForecast? For(Player actor)
    {
        if (actor.Game?.Services.Triggers is not { HasWatchedCombatForecast: true } manager) return null;
        List<(TriggeredAbility, CombatForecastRule)>? entries = null;
        foreach (var trigger in manager.CombatForecastTriggers)
            if (trigger.Definition is { If: null, When.CombatForecast: { } rule, Targets.Count: 0 }
                && trigger.Source is Permanent { IsPresentOnBattlefield: true, Controller.IsInGame: true } source
                && trigger.IsActiveFace() && source.EffectiveAbilities.Contains(trigger))
                (entries ??= []).Add((trigger, rule));
        return entries is null ? null : new(actor, entries);
    }

    internal CombatForecastTally Declaration(IReadOnlyList<AttackerDeclaration> attacks,
        out Dictionary<Permanent, AttackChange>? changes)
    {
        changes = null;
        var tally = new CombatForecastTally();
        if (attacks.Count == 0) return tally;
        var targets = new Dictionary<object, int>(ReferenceEqualityComparer.Instance);
        foreach (var attack in attacks)
            targets[attack.DefendingPlayerOrPlaneswalker] = targets.GetValueOrDefault(attack.DefendingPlayerOrPlaneswalker) + 1;
        foreach (var (trigger, rule) in entries)
            rule.AddDeclaration(trigger, actor, attacks, targets, ref tally, ref changes);
        return tally;
    }

    internal bool ValuesDeclaration => entries.Any(entry => entry.Rule.ValuesDeclaration);

    internal CombatForecastTally ForAttack(Permanent attacker, object attacked)
    {
        var key = (attacker, attacked);
        if (_assignments.TryGetValue(key, out var summary)) return summary;
        // A speculative assignment has no event ID and never advances the game's event clock.
        var matches = new WatchedSubjectMatches();
        foreach (var (trigger, rule) in entries)
            rule.Project(attacker, attacked, trigger, actor, ref matches, ref summary);
        _assignments.Add(key, summary);
        return summary;
    }

    internal CombatPlan KeepSafe(CombatPlan plan)
    {
        if (plan.Attackers.Count == 0) return plan;
        var life = actor.LifeTotal;
        var attackers = new List<AttackerDeclaration>(plan.Attackers.Count);
        foreach (var attack in plan.Attackers)
        {
            var value = ForAttack(attack.Attacker, attack.DefendingPlayerOrPlaneswalker);
            if (value.Removes(attack.Attacker) || value.LifeCost > 0 && value.LifeCost >= life) continue;
            life -= value.LifeCost;
            attackers.Add(attack);
        }
        return attackers.Count == plan.Attackers.Count ? plan : plan with { Attackers = attackers };
    }
}
