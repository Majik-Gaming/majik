using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Targeting;

namespace Majik.Core.Players.Agents;

/// <summary>One registry pass per declaration and one projection per legal assignment the bot considers.</summary>
internal sealed class WatchedCombatForecast(
    Player actor, IReadOnlyList<(TriggeredAbility Trigger, CombatForecastRule Rule)> entries,
    IReadOnlyDictionary<Permanent, int>? myriad)
{
    private readonly Dictionary<(Permanent, object), CombatForecastTally> _assignments = [];

    internal static WatchedCombatForecast? For(Player actor)
    {
        if (actor.Game is not { Services.Triggers: { HasWatchedCombatForecast: true } manager } game) return null;
        List<(TriggeredAbility, CombatForecastRule)>? entries = null;
        Dictionary<Permanent, int>? myriad = null;
        foreach (var trigger in manager.CombatForecastTriggers)
        {
            var rule = trigger.Definition is { If: null, Targets.Count: 0 } frame ? frame.CombatForecast : null;
            var makesCopies = trigger.KeywordName == Myriad.Keyword && game.Players.Count > 2;
            if (rule is null && !makesCopies || trigger.Source is not Permanent { IsPresentOnBattlefield: true, Controller.IsInGame: true } source
                || !trigger.IsActiveFace() || !source.EffectiveAbilities.Contains(trigger)) continue;
            if (rule is not null)
                (entries ??= []).Add((trigger, rule));
            else if (source.Controller == actor)
            {
                myriad ??= [];
                myriad[source] = myriad.GetValueOrDefault(source) + 1;
            }
        }
        return entries is null && myriad is null ? null : new(actor, entries ?? [], myriad);
    }

    internal CombatForecastTally Declaration(IReadOnlyList<AttackerDeclaration> attacks,
        out Dictionary<Permanent, AttackChange>? changes)
    {
        changes = null;
        var tally = new CombatForecastTally();
        if (attacks.Count == 0) return tally;
        Dictionary<object, List<AttackerDeclaration>>? targets = null;
        if (entries.Any(entry => entry.Trigger.Definition?.When is TriggerDef.AttacksAlone { DirectPlayer: true }
            or TriggerDef.DeclaredGroup { IsWhole: false }))
        {
            targets = new(ReferenceEqualityComparer.Instance);
            foreach (var attack in attacks)
            {
                var target = attack.DefendingPlayerOrPlaneswalker;
                if (!targets.TryGetValue(target, out var group)) targets.Add(target, group = []);
                group.Add(attack);
            }
        }
        foreach (var (trigger, rule) in entries)
            rule.AddDeclaration(trigger, actor, attacks, targets, ref tally, ref changes);
        return tally;
    }

    internal bool ValuesDeclaration => entries.Any(entry => entry.Rule.ValuesDeclaration);

    internal IEnumerable<(TriggerDef.DeclaredGroup Group, Permanent Source, Player Controller)> CountedGroups()
    {
        foreach (var (trigger, _) in entries)
            if (trigger.Definition?.When is TriggerDef.DeclaredGroup group
                && trigger.Source is Permanent { Controller: { } controller } source)
                yield return (group, source, controller);
    }

    internal CombatForecastTally ForAttack(Permanent attacker, object attacked)
    {
        var key = (attacker, attacked);
        if (_assignments.TryGetValue(key, out var summary)) return summary;
        // A speculative assignment has no event ID and never advances the game's event clock.
        var matches = new WatchedSubjectMatches();
        foreach (var (trigger, rule) in entries)
            rule.Project(attacker, attacked, trigger, actor, ref matches, ref summary);
        if (myriad?.TryGetValue(attacker, out var copies) == true)
            summary.InstructionValue += copies * MyriadValue(attacker, attacked);
        _assignments.Add(key, summary);
        return summary;
    }

    // CR 702.116a, 707.2. Value a copy on an open board using its copiable power.
    // This is across the table, so it never counts toward lethal on the declared defender.
    private int MyriadValue(Permanent attacker, object attacked)
    {
        if (actor.Game is not { } game || CreatureAttacksEvent.DefendingPlayerOf(attacked) is not { } defender
            || CopyEffects.CopiableValuesOf(attacker).Spec.Values is not { Power: > 0 and var power } copy
            || copy.Supertypes.Contains(CardSupertype.Legendary)) return 0;
        var worth = 0;
        foreach (var opponent in game.Players)
            if (opponent != defender && !opponent.HasLost && game.AreOpponents(actor.Id, opponent.Id)
                && !BattlefieldGroupGatherer.ControlledBy(opponent).Any(card =>
                    card is Permanent { IsTapped: false } blocker && CurrentCharacteristics.HasType(blocker, CardType.Creature)))
                worth += power;
        return worth;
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
