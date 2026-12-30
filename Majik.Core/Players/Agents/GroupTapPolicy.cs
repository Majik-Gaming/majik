using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;

namespace Majik.Core.Players.Agents;

/// <summary>Both bots value a group tap before it can change attackers or blockers (CR 508.1a, 509.1a).</summary>
internal static class GroupTapPolicy
{
    internal static bool IsGroup(EffectDef? effect) =>
        effect is EffectDef.Tap { Who: Affected.Each or Affected.ControlledByTarget };

    // What a spell waits for: a group tap that is its whole effect, or stands beside untaps of a group only.
    private static EffectDef.Tap? WaitsFor(EffectDef? effect)
    {
        if (IsGroup(effect)) return (EffectDef.Tap)effect!;
        if (effect is not EffectDef.Instructions { Steps: var steps }) return null;
        EffectDef.Tap? tap = null;
        for (var i = 0; i < steps.Count; i++)
        {
            if (IsGroup(steps[i])) tap ??= (EffectDef.Tap)steps[i];
            else if (steps[i] is not EffectDef.Untap { Who: Affected.Each }) return null;
        }
        return tap;
    }

    private static bool HasGroup(EffectDef.Modal modal)
    {
        for (var i = 0; i < modal.Modes.Count; i++)
            if (IsGroup(modal.Modes[i].Effect)) return true;
        return false;
    }

    internal static bool MayActBeforeAttackers(GameContext game)
    {
        var hand = game.Self.Zones.Hand.CardsView;
        for (var i = 0; i < hand.Count; i++)
        {
            if (hand[i] is not Card { Definition.Faces: [var face] }) continue;
            var effect = face.Spell?.Effect;
            if (WaitsFor(effect) is not null || effect is EffectDef.Modal modes && HasGroup(modes)) return true;
        }

        var board = game.Self.Zones.Battlefield.CardsView;
        for (var i = 0; i < board.Count; i++)
        {
            if (board[i] is not Permanent { IsPresentOnBattlefield: true, Definition.Faces: [var face] }) continue;
            for (var j = 0; j < face.Abilities.Count; j++)
                if (face.Abilities[j] is ActivatedAbilityDef activation && IsGroup(activation.Effect)) return true;
        }
        return false;
    }

    internal static bool HasWorthwhileMode(GameContext game, ICard card, SpellDefinition? definition = null)
    {
        definition ??= game.SpellDefinitions?.Invoke(card, game.Self);
        if (definition is null) return false;
        if (WaitsFor(definition.Effect) is not null) return !HoldsSpell(game, card, definition);
        if (definition.Effect is not EffectDef.Modal modal) return false;
        for (var i = 0; i < modal.Modes.Count; i++)
            if (IsGroup(modal.Modes[i].Effect) && !HoldsSpell(game, card, definition.OfMode(i))) return true;
        return false;
    }

    internal static bool HoldsSpell(GameContext game, ICard card, SpellDefinition definition)
    {
        if (HeldGroup(definition.Effect) is { } held)
        {
            var chooser = new TargetChooser(game.Self, card, SourceIsSpell: true);
            var targets = TargetEvaluator.Candidates(definition.TargetRequests[held.Slot].Spec, game, chooser);
            foreach (var target in targets)
                if (target is Player player && HeldGroupWorth(game, held.Group, player) > 0) return false;
            return true;
        }

        return WaitsFor(definition.Effect) is { } tap && HoldsTapSpell(game, card, definition, tap);
    }

    private static bool HoldsTapSpell(GameContext game, ICard card, SpellDefinition definition, EffectDef.Tap tap) =>
        Worth(game, tap, CurrentCharacteristics.HasType(card, CardType.Sorcery), slot =>
            TargetEvaluator.Candidates(definition.TargetRequests[slot].Spec, game, new TargetChooser(game.Self, card, SourceIsSpell: true))) <= 0;

    internal static bool WorthActivating(GameContext game, ActivatedAbility ability, ActivatedAbilityDef frame, EffectDef.Tap tap) =>
        Worth(game, tap, frame.Timing.SorcerySpeed, slot =>
            TargetEvaluator.Candidates(frame.Targets[slot], game, new TargetChooser(game.Self, (ICard)ability.Source))) > 0;

    internal static double Worth(GameContext game, EffectDef.Tap tap, bool mainPhase, Func<int, IEnumerable<object>> targets)
    {
        if (Moment(game, mainPhase) is not { } attacking) return 0;
        if (tap.Who is Affected.ControlledByTarget held)
            return targets(held.Slot).OfType<Player>().Select(p => Board(game, held.Group, p, attacking, p)).DefaultIfEmpty(0).Max();
        return tap.Who is Affected.Each each ? Board(game, each, game.Self, attacking) : 0;
    }

    internal static IReadOnlyList<object>? ChooseTarget(GameContext game, TargetRequest request, EffectDef? effect, int slot)
    {
        var hold = HeldGroup(effect);
        var group = hold ?? (effect as EffectDef.Tap)?.Who as Affected.ControlledByTarget;
        if (request.CopyRetarget is not null || group is null || group.Slot != slot) return null;
        Player? best = null;
        var bestWorth = double.NegativeInfinity;
        foreach (var candidate in request.LegalCandidates.OfType<Player>())
        {
            var value = hold is not null ? HeldGroupWorth(game, group.Group, candidate)
                : Moment(game, mainPhase: true) is { } attacking ? Board(game, group.Group, candidate, attacking, candidate) : 0;
            // Even off-window a compulsory trigger should spare the bot and its teammates.
            if (!Opponents(game.Self, candidate)) value -= 1;
            if (value <= bestWorth) continue;
            (best, bestWorth) = (candidate, value);
        }
        return best is null ? null : [best];
    }

    private static Affected.ControlledByTarget? HeldGroup(EffectDef? effect) =>
        effect is EffectDef.DoesNotUntapNextStep { TapFirst: true, Who: Affected.ControlledByTarget group } ? group : null;

    // An already tapped creature also loses the next chance to attack or block. Read the public board once for that seat.
    private static double HeldGroupWorth(GameContext game, Affected.Each group, Player player)
    {
        var worth = 0.0;
        foreach (var card in player.Zones.Battlefield.CardsView)
        {
            if (card is not Permanent { IsPresentOnBattlefield: true } permanent
                || !group.Includes(permanent, player) || !permanent.IsEffectivelyCreature()) continue;
            worth += 0.35 + Math.Max(0, permanent.GetEffectivePower()) * 0.2;
            if (!permanent.IsTapped) worth += 0.45;
        }
        return Opponents(game.Self, player) ? worth : -worth;
    }

    // On one's own turn, already declared attackers can still benefit if blocks are ahead (CR 509.1a).
    private static bool? Moment(GameContext game, bool mainPhase)
    {
        if (game.ActivePlayer == game.Self)
        {
            if (game.CurrentPhase == StepStateType.DeclareAttackers)
                return game.Combat?.Attacks.Count > 0 ? true : null;
            if (game.CurrentPhase == StepStateType.BeginningOfCombat || mainPhase && game.CanPrepareForCombat)
                return true;
        }
        else if (game.CurrentPhase == StepStateType.BeginningOfCombat && Opponents(game.Self, game.ActivePlayer))
            return false;
        return null;
    }

    private static double Board(GameContext game, Affected.Each group, Player relativeTo, bool attacking, Player? only = null)
    {
        var self = game.Self;
        var effects = self.Game?.Services.Effects;
        if (attacking && game.CurrentPhase != StepStateType.DeclareAttackers
            && !self.Zones.Battlefield.CardsView.OfType<Permanent>()
                .Any(p => CombatDeclarationRules.AttackerReason(p, self, effects) is null
                    && (only is not null && only != self || !group.Includes(p, relativeTo)))) return 0;

        var worth = 0.0;
        foreach (var player in game.AllPlayers)
        {
            if (!player.IsInGame || only is not null && player != only) continue;
            foreach (var card in player.Zones.Battlefield.CardsView)
            {
                if (card is not Permanent { IsPresentOnBattlefield: true, IsTapped: false } permanent
                    || permanent.Controller is not { } controller || !permanent.IsEffectivelyCreature()
                    || !group.Includes(permanent, relativeTo)) continue;
                if (!attacking)
                {
                    if (controller == game.ActivePlayer && CombatDeclarationRules.AttackerReason(permanent, controller, effects) is null)
                        worth += 0.4 + permanent.GetEffectivePower() * 0.2;
                }
                else if (Opponents(self, controller)) worth += 0.45;
                else if (controller == self && game.CurrentPhase != StepStateType.DeclareAttackers
                    && CombatDeclarationRules.AttackerReason(permanent, self, effects) is null) worth -= 0.65;
            }
        }
        return worth;
    }

    private static bool Opponents(Player self, Player other) =>
        self != other && self.Game?.AreOpponents(self.Id, other.Id) != false;
}
