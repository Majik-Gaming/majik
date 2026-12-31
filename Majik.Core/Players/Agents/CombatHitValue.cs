using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Game;
using Majik.Core.Targeting;

namespace Majik.Core.Players.Agents;

/// <summary>Public rewards for a singular watched hit. The caller accounts for blocks and damage prevention (CR 510.2).</summary>
internal static class CombatHitValue
{
    internal static bool CanMatter(Player player)
    {
        if (player.Game?.Services.Triggers.CombatForecastTriggers is not { } triggers) return false;
        for (var i = 0; i < triggers.Count; i++)
            if (Watches(triggers[i].Definition)) return true;
        return false;
    }

    internal static bool Watches(TriggeredAbilityDef? frame) => frame is
    {
        When: TriggerDef.ObjectHitsAPlayer or TriggerDef.YourCreatureSubtypeHitsAPlayer
            or TriggerDef.AttachedCreatureHitsAPlayer,
    } or { When: TriggerDef.CombatDamageSelf, Targets.Count: > 0 };

    internal static bool IncludesOptional(TriggeredAbilityDef frame) =>
        Watches(frame) || frame.When is TriggerDef.YourCreaturesHitAPlayer or TriggerDef.YourCreatureSubtypeGroupHitsAPlayer;

    internal static double OnHit(TriggeredAbility trigger, Permanent attacker, Player defender)
    {
        if (attacker.Controller is not { } actor || MatchingFrame(trigger, attacker, defender) is not { } frame
            || trigger.Source is not Permanent { Controller: { } controller } source) return 0;
        var worth = Value(frame, actor, controller, attacker, defender, source);
        return !frame.OnceEachTurn && CombatAbilities.HasDoubleStrike(attacker) ? worth * 2d : worth;
    }

    internal static TriggeredAbilityDef? MatchingFrame(TriggeredAbility trigger, Permanent attacker, Player defender)
    {
        if (trigger.Definition is not { } frame || !Watches(frame)
            || attacker.Controller is not { } actor
            || trigger.Source is not Permanent { IsPresentOnBattlefield: true, Controller.IsInGame: true } watcher
            || !trigger.IsActiveFace() || !watcher.EffectiveAbilities.Contains(trigger)) return null;

        var controller = watcher.Controller!;
        var matches = frame.When switch
        {
            TriggerDef.CombatDamageSelf hit => ReferenceEquals(attacker, watcher) && Triggers.IsDamagedSeat(hit.To, controller, defender),
            TriggerDef.ObjectHitsAPlayer hit => hit.Recipient.Matches(hit.To, controller, watcher, defender, null)
                && (hit.IncludesSource && ReferenceEquals(watcher, attacker)
                    || hit.Subject.Matches(attacker, watcher, controller, atDeclaration: true)),
            TriggerDef.YourCreatureSubtypeHitsAPlayer hit => actor == controller
                && CurrentCharacteristics.HasSubtype(attacker, hit.Subtype),
            TriggerDef.AttachedCreatureHitsAPlayer hit => ReferenceEquals(watcher.AttachedTo, attacker)
                && hit.Recipient.Matches(hit.Damaged, controller, watcher, defender, null),
            _ => false,
        };
        if (!matches) return null;
        if (frame.If is not null || frame.OnceEachTurn)
        {
            using var clock = LogicalClockScope.Push(new LogicalClock());
            if (actor.Game?.Services.Triggers.PreviewCombatTrigger(trigger,
                new CombatDamageDealtEvent(attacker, defender, attacker.CombatDamagePower())) is null) return null;
        }
        return frame;
    }

    internal static int DrawWorth(Player actor, Player recipient, int count, bool optional)
    {
        var expected = PairedDrawPolicy.Expected(recipient, count);
        if (optional && (!Primitives.Fx.MayChooseToDraw(recipient, count) || expected >= recipient.Zones.Library.Count)) return 0;
        var value = expected <= recipient.Zones.Library.Count ? CreatureSacrificeActivationPolicy.PointsPerCard * expected
            : recipient.Replacements?.SavesFromEmptyLibrary(recipient) == true ? 0 : -SacrificeGain.Win;
        return CardData.ContextOpponents.AreOpposed(actor, recipient) ? -value : value;
    }

    internal static int Value(TriggeredAbilityDef frame, Player actor, Player controller, Permanent attacker, Player defender, ICard source)
    {
        if (frame.Effect is EffectDef.CreateCreatureTokens { MayByTriggeringController: true } tokens
            && attacker.Controller is { } creator)
            return (CardData.ContextOpponents.AreOpposed(actor, creator) ? -1 : 1) * (int)tokens.OpenHitReward;
        var worth = frame.Effect.AttackInstructionValue(new(actor, controller, attacker.Controller, defender, defender, frame.Optional));
        if (frame.Targets.Count == 0) return worth;
        if (controller.Game is not { } game) return 0;
        var view = new GameContext(controller, game.Players, attacker.Controller!, game.TurnNumber, game.CurrentStep, game.Services.Stack);
        var chooser = new TargetChooser(controller, source)
        {
            ThatPlayer = defender,
            DefendingPlayer = defender,
        };
        int? targeted = null;
        foreach (var target in frame.Targets)
        {
            var candidates = TargetEvaluator.Candidates(target, view, chooser);
            if (candidates.Count < target.Min || candidates.Count == 0) return 0;
            if (frame.Targets.Count != 1) continue;
            targeted = frame.Effect switch
            {
                EffectDef.Destroy => candidates.OfType<Permanent>()
                    .Where(card => !CombatAbilities.HasIndestructible(card))
                    .Select(card => (CardData.ContextOpponents.AreOpposed(controller, card.Controller) ? 1 : -1)
                        * SacrificeTradePolicy.Value(card)).DefaultIfEmpty().Max(),
                EffectDef.ReturnFromGraveyard returns => candidates.Max(card => GraveyardReturnPolicy.TargetValue(returns, card, controller)),
                _ => null,
            };
            if ((frame.Optional || target.Min == 0) && targeted < 0) targeted = 0;
        }
        var sign = CardData.ContextOpponents.AreOpposed(actor, controller) ? -1 : 1;
        if (targeted is { } value) return worth + sign * value;
        return worth == 0 ? sign * 2 : worth;
    }
}
