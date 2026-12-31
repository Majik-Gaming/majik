using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Rules;
using Majik.Core.Spells;
using Majik.Core.Stack;
using Majik.Core.StateMachine;
using Progress = Majik.Core.Combat.CombatState.DamageProgress;

namespace Majik.Core.Players.Agents;

/// <summary>Values the opposing object removed from the stack and the combat damage a turn-wide shield would save.</summary>
internal static class InteractionWorth
{
    internal static int Counter(GameContext game, IStackObject target)
    {
        if (game.Stack.IsResolving(target) || !CounterRules.CanBeCountered(target)) return 0;
        var self = game.Self;
        if (target.Controller == self || self.Game?.AreOpponents(self.Id, target.Controller.Id) == false) return -1;
        var item = StackEntry.Unwrap(target) as IStackObject ?? target;
        // Another counter of the bot's own is already waiting for it.
        if (OwnWaiting(game).Any(own => own.Effect is EffectDef.CounterSpell
                && OntoTheStack.TargetsOf(own.Item).Any(named => ReferenceEquals(StackEntry.Unwrap(named), item))))
            return 0;
        var saved = 0;
        foreach (var threatened in OntoTheStack.TargetsOf(item).OfType<Permanent>().Distinct())
            if (threatened.Controller == self && SacrificeSituation.IsDoomed(threatened))
                saved += SacrificeTradePolicy.GiveUpValue(threatened);
        return saved + (item is ISpell spell ? 2 * SpellManaValue.Of(spell) + 1 : Spent(item));
    }

    /// <summary>A countered ability costs its controller only what they paid, for its source can do it again
    /// (CR 113.7a): a point for each mana, a card for each further price but {T}. A trigger was free and is gone.</summary>
    private static int Spent(IStackObject item)
    {
        if (item is not IActivatedAbility ability) return CreatureSacrificeActivationPolicy.PointsPerCard + 1;
        var spent = 1;
        foreach (var cost in ability.Costs)
            spent += cost switch
            {
                ManaCostCost mana => mana.CostFor(item.Controller).CheapestTotal,
                AdditionalCost { CostType: AdditionalCostType.Tap } => 0,
                _ => CreatureSacrificeActivationPolicy.PointsPerCard,
            };
        return spent;
    }

    private static IEnumerable<(IStackObject Item, EffectDef Effect)> OwnWaiting(GameContext game)
    {
        foreach (var entry in game.Stack.TargetableOnStack())
            if (ReferenceEquals(entry.Controller, game.Self) && StackEntry.Unwrap(entry) is IStackObject item
                && ChosenSourceShieldWorth.EffectOf(item, game) is { } effect)
                yield return (item, effect);
    }

    internal static int Fog(GameContext game, Func<Permanent, bool>? givesUp = null, DamageMatch? match = null,
        DamageMatchBindings bindings = default)
    {
        // Wait until blockers have been declared so an available block is not mistaken for a lethal hit (CR 509.1h).
        if (game.Combat is not { BlockersDeclared: true, CombatDamageDealt: false } combat || combat.AttackRecords.IsEmpty
            || game.CurrentPhase == StepStateType.EndOfCombat || game.Self.Game?.Services.Replacements is not { } bus
            || match is null && TurnDamageWorth.Waiting(game))
            return 0;

        var self = game.Self;
        var fighting = game.AllPlayers.SelectMany(seat => seat.Zones.Battlefield.CardsView)
            .OfType<Permanent>().Where(permanent => permanent.IsPresentOnBattlefield && givesUp?.Invoke(permanent) != true)
            .ToDictionary(permanent => permanent.Ref);
        var blockers = combat.BlockRecords.ToLookup(block => block.Attacker);
        var players = game.AllPlayers.ToDictionary(player => player.Id);
        var open = Loss(withShield: false);
        var shielded = Loss(withShield: true);
        // One of several lethal attackers stopped: the next shield can finish the work, and a player who dies keeps nothing.
        var onTheWay = open.Lethal && shielded.Lethal && shielded.Harm < open.Harm ? 1_000 : 0;
        return open.Value - shielded.Value + onTheWay;

        (int Value, int Harm, bool Lethal) Loss(bool withShield)
        {
            // Each alternative spends its own pools, once across both strikes (CR 615.7).
            var preview = bus.HasSpendableDamageReplacement() || fighting.Values.Any(ShieldCounter.Protects)
                ? bus.PreviewProposedDamageSequence(greatest: false) : null;
            var dead = new HashSet<ObjectRef>();
            var marked = new Dictionary<Permanent, (int Amount, bool Deadly)>();
            var struck = new Dictionary<Permanent, int>();
            var ownHarm = new OpponentThreat.Harm();
            var enemyDamage = 0;
            var spent = 0;
            var strikeStep = 0;
            // CR 510.4: the first-strike result decides which creatures are left for regular damage.
            if (combat.DamageStep is Progress.Starting or Progress.FirstStrike) Strike(CombatAbilities.HasFirstOrDoubleStrike);
            Strike(creature => CombatAbilities.HasDoubleStrike(creature)
                || !(combat.FirstStrikers?.Contains(creature.Ref) ?? CombatAbilities.HasFirstOrDoubleStrike(creature)));
            var lethal = ownHarm.Kills(self) || struck.Any(hit => OpponentThreat.CommanderKills(self, hit.Key, hit.Value));
            var harm = ownHarm.Life + ownHarm.Poison;
            return (harm + spent - enemyDamage + (lethal ? 10_000 : 0), harm, lethal);

            void Strike(Func<Permanent, bool> deals)
            {
                strikeStep++;
                foreach (var attack in combat.AttackRecords)
                {
                    if (dead.Contains(attack.Attacker) || !fighting.TryGetValue(attack.Attacker, out var attacker)) continue;
                    var remaining = deals(attacker) ? attacker.CombatDamagePower() : 0;
                    foreach (var block in blockers[attack.Attacker])
                    {
                        if (dead.Contains(block.Blocker) || !fighting.TryGetValue(block.Blocker, out var blocker)) continue;
                        var dealt = Math.Min(remaining, Math.Max(0,
                            CombatDamageAssignment.Lethal(attacker, blocker) - marked.GetValueOrDefault(blocker).Amount));
                        Mark(blocker, dealt, attacker);
                        remaining -= dealt;
                        if (deals(blocker)) Mark(attacker, blocker.CombatDamagePower(), blocker);
                    }

                    if (combat.WasBlocked(attack.Attacker) && !CombatAbilities.HasTrample(attacker)) continue;
                    if (attack.Target.Permanent is { } attacked)
                    {
                        if (fighting.TryGetValue(attacked, out var permanent))
                        {
                            var reached = Arrives(permanent, remaining, attacker);
                            spent += permanent.Controller == self ? reached : -reached;
                        }
                        continue;
                    }
                    if (!players.TryGetValue(attack.Target.DefendingPlayer, out var defender)) continue;
                    remaining = Arrives(defender, remaining, attacker);
                    if (remaining == 0) continue;
                    if (ReferenceEquals(defender, self))
                    {
                        struck[attacker] = struck.GetValueOrDefault(attacker) + remaining;
                        ownHarm += OpponentThreat.HarmOf(attacker, remaining);
                    }
                    else if (attacker.Controller == self) enemyDamage += remaining;
                }

                foreach (var (creature, hit) in marked)
                {
                    if (CombatAbilities.HasIndestructible(creature) || !SacrificeSituation.DiesOf(hit, creature)
                        || !dead.Add(creature.Ref) || creature.HasRegenerationShield
                        || RegenerationWorth.Pending(game, creature)) continue;
                    spent += (creature.Controller == self ? 1 : -1) * SacrificeTradePolicy.GiveUpValue(creature);
                }
            }

            void Mark(Permanent creature, int amount, Permanent source)
            {
                amount = Arrives(creature, amount, source);
                if (amount == 0) return;
                var before = marked.GetValueOrDefault(creature);
                marked[creature] = (before.Amount + amount, before.Deadly || CombatAbilities.HasDeathtouch(source));
            }

            int Arrives(object target, int amount, Permanent source) =>
                amount <= 0 || DamageFunnel.IntentFor(target, amount, source, combat: true) is not { } hit
                    || withShield && !bus.CantBePrevented(hit) && (match is null || match.Matches(hit, bindings))
                    ? 0 : preview is null ? bus.DamageArriving(hit)
                    : preview(hit, null, strikeStep) is { } result && result.Target == target ? result.Amount : 0;
        }
    }
}
