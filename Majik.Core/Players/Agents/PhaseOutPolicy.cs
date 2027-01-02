using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Game.Activating;
using Majik.Core.Rules;
using Majik.Core.Stack;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;

namespace Majik.Core.Players.Agents;

/// <summary>Both bots protect their own threatened permanents and time self-phasing flash entries for the next untap.</summary>
public static class PhaseOutPolicy
{
    internal static bool WaitsForEntry(GameContext game, ICard card)
    {
        if (ProtectiveEntry(card) is not { } target || !TimingRules.CanCastAtInstantSpeed(card, game.Self))
            return false;
        // Quiet priority at the close of the previous turn brings the source back before our attack (CR 502.1).
        var self = game.Self;
        var currentGame = self.Game;
        if (game.CurrentPhase == StepStateType.End && game.ActivePlayer != self
            && currentGame is { Services: { ExtraTurns.Pending: 0 } services }
            && !(services.Registries.UntapSteps.StepSkips?.ContainsKey(self.Id) ?? false)
            && currentGame.NextInTurnOrder(game.ActivePlayer) == self) return false;
        return !HasCreatureToSave(game, card, target);
    }

    internal static bool ProtectsInCombat(GameContext game, ICard card) =>
        ProtectiveEntry(card) is { } target ? HasCreatureToSave(game, card, target)
            : (CurrentCharacteristics.HasType(card, CardType.Instant) || CurrentCharacteristics.HasType(card, CardType.Sorcery))
                && game.SpellDefinitions?.Invoke(card, game.Self) is { Effect: { } effect } definition
                && Aims(effect) is { } phasing && BestScore(game, definition, phasing, card) > 0;

    /// <summary>The target slot a phase-out of <paramref name="effect"/> aims at, alone or as a step, or null.</summary>
    internal static Affected.Target? Aims(EffectDef effect)
    {
        if (effect is EffectDef.PhaseOut { Who: Affected.Target alone }) return alone;
        if (effect is not EffectDef.Sequence sequence) return null;
        foreach (var step in sequence.Steps)
            if (step is EffectDef.PhaseOut { Who: Affected.Target aimed }) return aimed;
        return null;
    }

    /// <summary>Whether a spell that phases out <paramref name="aimed"/> waits: nothing it may choose is threatened or fights
    /// a losing or winning combat, and the spell does nothing else worth a card, or could only take the bot's own.</summary>
    internal static bool HoldsSpell(SpellDefinition definition, Affected.Target aimed, ICard card, GameContext game)
    {
        var best = BestScore(game, definition, aimed, card);
        if (best > 0) return false;
        var other = definition.Effect is EffectDef.Sequence steps
            && steps.Steps.Any(static step => step is not (EffectDef.PhaseOut or EffectDef.PutCounters));
        return !other || best < 0 && definition.TargetRequests[aimed.Slot].MinTargets > 0;
    }

    private static int BestScore(GameContext game, SpellDefinition definition, Affected.Target aimed, ICard card)
    {
        var best = int.MinValue;
        if (aimed.Slot >= definition.TargetRequests.Count) return best;
        foreach (var candidate in TargetEvaluator.Candidates(definition.TargetRequests[aimed.Slot].Spec, game,
            new TargetChooser(game.Self, card, SourceIsSpell: true)))
            if (candidate is Permanent permanent) best = Math.Max(best, Score(game, permanent));
        return best;
    }

    private static TargetSpec? ProtectiveEntry(ICard card)
    {
        var abilities = card.Abilities;
        for (var i = 0; i < abilities.Count; i++)
            if (abilities[i] is TriggeredAbility { Definition:
                {
                    When: TriggerDef.EntersSelf, Targets: [var target],
                    Effect: EffectDef.PhaseOut { Who: Affected.Target { JoinedSource: not null } },
                } }) return target;
        return null;
    }

    private static bool HasCreatureToSave(GameContext game, ICard card, TargetSpec target) =>
        TargetEvaluator.Candidates(target, game, new TargetChooser(game.Self, card, SourceIsSpell: false))
            .OfType<Permanent>().Any(permanent => WorthSaving(game, permanent));

    internal static IReadOnlyList<object>? Pick(GameContext game, TargetRequest request)
    {
        if (request.CopyRetarget is not null) return null;
        // The request of a spell leaves its instruction to the spell being cast (CR 601.2c).
        var casting = request.Effect is null
            ? game.Stack.BeingCast.LastOrDefault(cast => ReferenceEquals(cast.Caster, game.Self)) : null;
        var (effect, slot) = TargetEffect.InstructionOf(
            request.Effect ?? (casting is null ? null : game.SpellDefinitions?.Invoke(casting.Card, game.Self)?.Effect),
            request, request.RequirementIndex);
        if (effect is null || Aims(effect)?.Slot != slot) return null;

        if (request.MaxTargets == 0) return [];
        if (request.MaxTargets == 1)
        {
            Permanent? best = null;
            var bestScore = request.MinTargets == 0 ? 0 : int.MinValue;
            foreach (var candidate in request.LegalCandidates)
            {
                if (candidate is not Permanent permanent) continue;
                var score = Score(game, permanent);
                if (score <= bestScore) continue;
                best = permanent;
                bestScore = score;
            }
            return best is null ? [] : [best];
        }

        List<object>? choices = null;
        List<object>? required = null;
        foreach (var candidate in request.LegalCandidates)
        {
            if (candidate is not Permanent permanent) continue;
            if (Score(game, permanent) > 0)
            {
                (choices ??= []).Add(permanent);
                if (choices.Count == request.MaxTargets) return choices;
            }
            else if ((required?.Count ?? 0) + (choices?.Count ?? 0) < request.MinTargets)
                (required ??= []).Add(permanent);
        }
        if (required is null) return choices ?? [];
        choices ??= [];
        for (var i = 0; choices.Count < request.MinTargets && i < required.Count; i++) choices.Add(required[i]);
        return choices;
    }

    /// <summary>Whether <paramref name="ability"/> only phases something out, which <see cref="WorthActivating"/> judges whole.</summary>
    public static bool Judges(IActivatedAbility ability) =>
        ability is ActivatedAbility { Definition: ActivatedAbilityDef { Effect: EffectDef.PhaseOut } };

    public static bool WorthActivating(ActivatedAbility ability, GameContext game)
    {
        if (ability.Definition is not ActivatedAbilityDef { Effect: EffectDef.PhaseOut phase }) return true;
        if (phase.Who is Affected.ThisObject)
            return ability.Source is Permanent permanent && WorthSaving(game, permanent);
        if (phase.Who is Affected.AttachedHost)
            return ability.Source is Permanent { AttachedTo: { } host }
                && host.Controller == game.Self && WorthSaving(game, host);
        return ActivationTargetPreview.Single(ability, game, game.Self.Game?.Services.Effects) is { } offer
            && offer.LegalCandidates.OfType<Permanent>().Any(candidate => Score(game, candidate) > 0);
    }

    /// <summary>What phasing out all of <paramref name="group"/>, the creatures of one player, gains the bot. Before its attack
    /// it also clears the way for its own attackers (CR 509.1a, 702.26b).</summary>
    internal static int GroupScore(GameContext game, IReadOnlyList<Permanent> group)
    {
        var total = group.Sum(permanent => Score(game, permanent));
        if (game.ActivePlayer != game.Self || game.CurrentPhase != StepStateType.PreCombatMain
            || group.FirstOrDefault(static permanent => !permanent.IsTapped)?.Controller is not { } blocker || blocker == game.Self
            || blocker.Zones.Battlefield.CardsView.OfType<Permanent>().Any(other => !other.IsTapped
                && other.IsEffectivelyCreature() && !group.Contains(other))) return total;
        return total + game.Self.Zones.Battlefield.CardsView.OfType<Permanent>()
            .Where(attacker => attacker.IsEffectivelyCreature() && BlockLegality.CanAttack(attacker, out _, attacker.ActiveEffects))
            .Sum(attacker => Math.Max(0, attacker.CombatDamagePower()));
    }

    private static int Score(GameContext game, Permanent permanent)
    {
        if (permanent.Controller == game.Self)
            return WorthSaving(game, permanent) ? 2 + SacrificeTradePolicy.GiveUpValue(permanent) : -1;
        // Taking a blocker out lets our attacker keep fighting. Taking an attacker out saves its defender.
        if (CombatStatus.Of(permanent) is not { CombatDamageDealt: false } combat) return 0;
        return permanent.IsAttacking() && combat.DefendingPlayerOf(permanent) == game.Self
            || combat.AttackersBlockedBy(permanent).Any(attacker => attacker.Controller == game.Self)
                ? 1 + SacrificeTradePolicy.GiveUpValue(permanent) : 0;
    }

    // A way out already waiting on the stack is enough (CR 117.3c).
    internal static bool ThreatensCreature(GameContext game, Permanent permanent) =>
        permanent.IsEffectivelyCreature()
        && !game.Stack.GetAll().Any(waiting => waiting is ActivatedAbility own && ReferenceEquals(own.Source, permanent))
        && WorthSaving(game, permanent);

    private static bool WorthSaving(GameContext game, Permanent permanent)
    {
        if (OnlyBlocker(game, permanent)) return false;
        foreach (var waiting in game.Stack.GetAll())
        {
            if (waiting.Controller == game.Self) continue;
            var effect = waiting switch
            {
                Spells.Spell spell => game.SpellDefinitions?.Invoke(spell.Card, spell.Controller)?.AsAnnounced(spell.WasKicked).Effect,
                TriggeredAbility trigger => trigger.DefinedEffect,
                ActivatedAbility { Definition: ActivatedAbilityDef action } => action.Effect,
                _ => null,
            };
            var aims = OntoTheStack.TargetsOf(waiting);
            if (aims.Contains(permanent) && Threatens(effect, permanent, waiting)) return true;
            if (aims.Count == 0 && effect?.Removes is { } group && group.IncludesFor(waiting, permanent)) return true;
        }

        if (game.CurrentPhase != StepStateType.DeclareBlockers
            || CombatStatus.Of(permanent) is not { CombatDamageDealt: false } combat
            || CombatAbilities.HasIndestructible(permanent)) return false;
        var damage = 0;
        foreach (var fighter in combat.BlockersOf(permanent).Concat(combat.AttackersBlockedBy(permanent)))
        {
            var power = Math.Max(0, fighter.CombatDamagePower());
            if (power > 0 && CombatAbilities.HasKeyword(fighter, "Deathtouch")) return true;
            damage += power;
        }
        return damage > 0 && damage >= permanent.GetEffectiveToughness() - permanent.MarkedDamage;
    }

    private static bool Threatens(EffectDef? effect, Permanent permanent, IStackObject waiting)
    {
        if (effect is EffectDef.Sequence sequence)
            return sequence.Steps.Any(step => Threatens(step, permanent, waiting));
        if (effect is EffectDef.Exile or EffectDef.ExileThenReturn or EffectDef.ReturnToOwnersHand) return true;
        return effect?.DescribeRecipientChange() is { Helps: false } change
            && !CombatAbilities.HasIndestructible(permanent)
            && (change.Destroys || change.Damage is { } amount
                && amount + permanent.MarkedDamage >= permanent.GetEffectiveToughness())
            && (change.Who is not Affected.Each group || group.IncludesFor(waiting, permanent));
    }

    private static bool OnlyBlocker(GameContext game, Permanent permanent)
    {
        if (game.ActivePlayer == game.Self || !permanent.IsEffectivelyCreature()
            || CombatStatus.Of(game.Self) is not { CombatDamageDealt: false } combat) return false;
        foreach (var attacker in combat.AttackingCreatures(game.Self))
        {
            if (game.CurrentPhase == StepStateType.DeclareAttackers
                && BlockLegality.CanBlock(permanent, attacker, out _, permanent.ActiveEffects))
            {
                if (!game.Self.Zones.Battlefield.CardsView.OfType<Permanent>().Any(blocker => blocker != permanent
                    && BlockLegality.CanBlock(blocker, attacker, out _, blocker.ActiveEffects))) return true;
            }
            else if (combat.BlockersOf(attacker) is [var sole] && sole == permanent) return true;
        }
        return false;
    }
}
