using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Costs;
using Majik.Core.Decisions;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using StackSpell = Majik.Core.Spells.Spell;
using Majik.Core.StateMachine;

namespace Majik.Core.Players.Agents;

/// <summary>Value only the legal state change using the public board and the current combat window (CR 701.26).</summary>
internal static class TapOrUntapWorth
{
    internal sealed record Offer(Permanent Target) : DecisionContext(DecisionReason.Declarative, $"Tap or untap {Target.Name}");

    internal static string Answer(ChooseOne<string> decision, Offer offer) =>
        offer.View is { } game && Value(game, offer.Target) > 0 ? decision.Options[0] : EffectDef.TapOrUntap.Decline;

    internal static bool Affects(EffectDef? effect, int slot)
    {
        if (effect is EffectDef.TapOrUntap tap) return tap.JoinedTargetSlot == slot;
        if (effect is not EffectDef.Sequence sequence) return false;
        for (var i = 0; i < sequence.Steps.Count; i++)
            if (Affects(sequence.Steps[i], slot)) return true;
        return false;
    }

    internal static bool NamesActivation(IActivatedAbility ability) => ActivationFrame(ability) is not null;

    internal static ActivatedAbilityDef? ActivationFrame(IActivatedAbility ability) =>
        ability is ActivatedAbility { Definition: ActivatedAbilityDef frame, Source: Permanent }
            && Affects(frame.Effect, 0) ? frame : null;

    internal static int Value(GameContext game, Permanent target, Permanent? spent = null, IReadOnlyList<ICost>? costs = null, int shrink = 0)
    {
        if (!target.IsPresentOnBattlefield || target.Controller is not { IsInGame: true } controller
            || target == spent || shrink > 0 && SacrificeGain.ShrinksToDeath(target, shrink)) return 0;
        if (target.IsTapped)
        {
            if (controller != game.Self || SacrificeSituation.IsDoomed(target)) return 0;
            var stun = target.Counters.Count(CounterType.Stun);
            if (stun > 1) return 0;
            if (stun == 0)
            {
                var power = UntapWorth.AttackersItCouldBlock(game, target)
                    .Select(attacker => BlockingValue(target, attacker, shrink)).DefaultIfEmpty().Max();
                if (power > 0) return power;
            }
            var useful = UntapWorth.For(game, target, costs ?? [], permanent => permanent == spent);
            return stun == 0 ? useful * 2 : useful;
        }

        if (!target.IsEffectivelyCreature() || !ContextOpponents.AreOpposed(game.Self, controller)
            || SacrificeSituation.IsDoomed(target)) return 0;
        var effects = game.Self.Game?.Services.Effects;
        if (game.ActivePlayer == controller && game.CanPrepareForCombat
            && CombatDeclarationRules.AttackerReason(target, controller, effects) is null)
            return Math.Max(0, target.CombatDamagePower());
        if (game.ActivePlayer != game.Self) return 0;

        var threat = 0;
        if (game.CurrentPhase == StepStateType.DeclareAttackers && game.Combat is { BlockersDeclared: false } combat)
        {
            foreach (var attacker in combat.AttackingCreatures())
                if (combat.AttackOf(attacker)?.Target.DefendingPlayer == controller.Id)
                    Check(attacker);
        }
        else if (game.CanPrepareForCombat)
        {
            foreach (var card in game.Self.Zones.Battlefield.CardsView)
                if (card is Permanent attacker && CombatDeclarationRules.AttackerReason(attacker, game.Self, effects) is null)
                    Check(attacker);
        }
        return threat;

        void Check(Permanent attacker)
        {
            if (attacker == spent || !BlockLegality.CanBlock(target, attacker, effects)) return;
            var power = attacker.CombatDamagePower();
            if (power > 0)
                threat = Math.Max(threat, power + (OpponentThreat.TakesTheLastLife(controller, power) ? 8 : 2) + target.CombatDamagePower());
        }
    }

    internal static int BlockingValue(Permanent blocker, Permanent attacker, int shrink = 0)
    {
        var power = attacker.CombatDamagePower();
        if (power <= 0) return 0;
        var kills = blocker.CombatDamagePower() - shrink >= attacker.GetEffectiveToughness() - attacker.MarkedDamage;
        var survives = blocker.GetEffectiveToughness() - blocker.MarkedDamage - shrink > power;
        var lethal = blocker.Controller is { } controller && OpponentThreat.TakesTheLastLife(controller, power);
        return 2 + power + (kills ? 2 : 0) + (survives ? 3 : -3) + (lethal ? 8 : 0);
    }

    internal static HashSet<Permanent>? PendingTargets(GameContext game)
    {
        HashSet<Permanent>? pending = null;
        foreach (var entry in game.Stack.ObjectsTopFirst)
        {
            if (entry.Controller != game.Self || entry.IsResolving) continue;
            (EffectDef? effect, IReadOnlyList<IReadOnlyList<object>>? targets) = entry switch
            {
                ActivatedAbility { Definition: ActivatedAbilityDef frame } activate => (frame.Effect, activate.ChosenTargets),
                TriggeredAbility { DefinedEffect: { } defined } trigger => (defined, trigger.ChosenTargets),
                StackSpell { Program.Origin.Face.Spell.Effect: { } printed } spell => (printed, spell.AnnouncedTargets),
                _ => (null, null),
            };
            if (effect is null || targets is null) continue;
            for (var slot = 0; slot < targets.Count; slot++)
                if (Affects(effect, slot) || effect is EffectDef.Tap or EffectDef.Untap && effect.JoinedTargetSlot == slot)
                    foreach (var candidate in targets[slot])
                        if (candidate is Permanent target) (pending ??= []).Add(target);
        }
        return pending;
    }

    internal static int Aim(GameContext game, EffectDef effect, Permanent target, int slot,
        Permanent? spent = null, IReadOnlyList<ICost>? costs = null)
    {
        if (effect is not EffectDef.Sequence sequence) return Value(game, target, spent, costs);
        foreach (var step in sequence.Steps)
        {
            if (step is not EffectDef.PutCounters { Who: Affected.Target who } counters || who.Slot != slot) continue;
            var placement = CounterPlacementWorth.Project(target, game.Self, counters);
            var shrink = counters.Counter == CounterType.MinusOneMinusOne
                && Services.CountersService.CanPut(new CounterAddIntent(target, counters.Counter, counters.Count)
                    { PutBy = game.Self, ByEffect = true }) ? counters.Count : 0;
            if (placement == 0 && shrink > 0
                && target.Controller is { } foe && ContextOpponents.AreOpposed(game.Self, foe)
                && game.Combat?.AttackOf(target)?.Target.DefendingPlayer == game.Self.Id)
                placement = Math.Min(shrink, Math.Max(0, target.CombatDamagePower()));
            return Value(game, target, spent, costs, shrink) + placement;
        }
        return Value(game, target, spent, costs);
    }
}
