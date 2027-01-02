using Majik.Core.Abilities;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Primitives;
using Majik.Core.Players.Agents.BotPolicies;
using Majik.Core.Targeting;

namespace Majik.Core.Players.Agents;

/// <summary>Public rewards for a singular watched hit. The caller accounts for blocks (CR 510.2).</summary>
internal static class CombatHitValue
{
    internal static bool CanMatter(Player player)
    {
        if (player.Game?.Services.Triggers is not { } manager) return false;
        if (manager.HasWatchedPlayerHits) return true;
        var triggers = manager.CombatForecastTriggers;
        for (var i = 0; i < triggers.Count; i++)
            if (Watches(triggers[i].Definition)) return true;
        return false;
    }

    internal static bool Watches(TriggeredAbilityDef? frame) => frame is
    {
        When: TriggerDef.ObjectHitsAPlayer or TriggerDef.YourCreatureSubtypeHitsAPlayer
            or TriggerDef.AttachedCreatureHitsAPlayer,
    } or { When: TriggerDef.CombatDamageSelf, Targets.Count: > 0 }
        || frame is { When: TriggerDef.CombatDamageSelf, Optional: false }
            && (DiscardWorth.GroupDraw(frame.Effect) > 0 || JoinedRow.IsCombatDamageTokenJoin(frame.Effect)
                || PredefinedTokensRow.HitArtifactCount(frame.Effect) is not null);

    internal static bool IncludesOptional(TriggeredAbilityDef frame) =>
        Watches(frame) || frame.When is TriggerDef.YourCreaturesHitAPlayer or TriggerDef.YourCreatureSubtypeGroupHitsAPlayer;

    // CR 120.8, 510.4, 615.7. Keep only hits that reach this player, in order. A shield spent on the
    // first strike can give the second a different set of legal targets.
    internal readonly record struct Hits(int First, int Second = 0)
    {
        internal Hits Add(int damage) => damage <= 0 ? this : First == 0 ? new(damage) : new(First, damage);
    }

    private static Hits OpenHits(Permanent attacker, Player defender)
    {
        var power = attacker.CombatDamagePower();
        var twice = CombatAbilities.HasDoubleStrike(attacker);
        if (twice && defender.Replacements?.HasSpendableDamageReplacement() == true
            && StandingDamageForecast.Preview(defender, static _ => false, includeSpendable: true) is { } preview)
        {
            var hits = default(Hits);
            for (var step = 1; step <= 2; step++)
            {
                var hit = preview(attacker, defender, power, attacker, null, wasBlocked: false, strikeStep: step);
                if (hit.Target == defender) hits = hits.Add(hit.Amount);
            }
            return hits;
        }
        var damage = StandingDamageForecast.Arriving(defender.Replacements, defender, power, attacker, combat: true);
        return new(damage, twice ? damage : 0);
    }

    internal static double OnHit(TriggeredAbility trigger, Permanent attacker, Player defender, ref Hits? forecast)
    {
        if (attacker.Controller is not { } actor || MatchingFrame(trigger, attacker, defender) is not { } frame
            || trigger.Source is not Permanent { Controller: { } controller } source) return 0;
        return ForHits(frame, actor, controller, attacker, defender, source, forecast ??= OpenHits(attacker, defender));
    }

    internal static int ForHits(TriggeredAbilityDef frame, Player actor, Player controller, Permanent attacker,
        Player defender, ICard source, Hits hits)
    {
        if (hits.First <= 0) return 0;
        var first = Value(frame, actor, controller, attacker, defender, source, hits.First);
        if (frame.OnceEachTurn || hits.Second <= 0
            || JoinedRow.IsCombatDamageTokenJoin(frame.Effect)
                && frame.Effect is EffectDef.Instructions { Steps: [EffectDef.SacrificeSource, _] }
                && SacrificeChoice.CanSacrifice(controller, attacker, default)) return first;
        return hits.Second == hits.First ? first * 2
            : first + Value(frame, actor, controller, attacker, defender, source, hits.Second);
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
                DamageFunnel.PlayerHit(attacker, defender, attacker.CombatDamagePower())) is null) return null;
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

    /// <param name="damage">What this hit would deal to <paramref name="defender"/>, which is the firing's "that much"
    /// (CR 510.2, 603.2); null where the forecast has no number, and a target bounded by it then has no candidate.</param>
    internal static int Value(TriggeredAbilityDef frame, Player actor, Player controller, Permanent attacker, Player defender,
        ICard source, int? damage)
    {
        // CR 510.2, 704.5b: a hit can force the attacker to draw more cards than remain in their library.
        if (frame is { When: TriggerDef.CombatDamageSelf, Optional: false }
            && DiscardWorth.GroupDraw(frame.Effect) is > 0 and var draws
            && DrawWorth(actor, controller, draws, optional: false) < 0) return -SacrificeGain.Win;
        var instruction = new AttackInstructionWorth(actor, controller, attacker.Controller, defender, defender, attacker, frame.Optional);
        if (damage is > 0 && JoinedRow.IsCombatDamageTokenJoin(frame.Effect))
            return instruction.ForController(TokenTriggerValue.HitJoin((EffectDef.Instructions)frame.Effect,
                controller, source as Permanent, damage.Value));
        if (damage is > 0 && PredefinedTokensRow.HitArtifactCount(frame.Effect) is { } artifacts)
            return instruction.ForController((int)PredefinedTokensWorth.AfterReplacements(
                (EffectDef.CreatePredefinedTokens)frame.Effect, controller, artifacts.Measure(source as Permanent, null, defender), givesUp: null));
        var worth = frame.Effect.AttackInstructionValue(instruction);
        if (frame.Targets.Count == 0) return worth;
        if (controller.Game is not { } game) return 0;
        var view = new GameContext(controller, game.Players, attacker.Controller!, game.TurnNumber, game.CurrentStep, game.Services.Stack);
        var chooser = new TargetChooser(controller, source)
        {
            ThatPlayer = defender,
            DefendingPlayer = defender,
            EventAmount = damage,
        };
        int? targeted = null;
        foreach (var target in frame.Targets)
        {
            var candidates = TargetEvaluator.Candidates(target, view, chooser);
            if (candidates.Count < target.Min || candidates.Count == 0) return 0;
            if (frame.Targets.Count != 1) continue;
            targeted = candidates.Max(card => frame.Effect.CombatHitTargetValue(card, controller));
            if ((frame.Optional || target.Min == 0) && targeted < 0) targeted = 0;
        }
        var sign = CardData.ContextOpponents.AreOpposed(actor, controller) ? -1 : 1;
        if (targeted is { } value) return worth + sign * value;
        return worth == 0 ? sign * 2 : worth;
    }
}
