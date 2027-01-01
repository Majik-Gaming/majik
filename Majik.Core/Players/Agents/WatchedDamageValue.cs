using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Players.Agents.BotPolicies;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Targeting;

namespace Majik.Core.Players.Agents;

/// <summary>Forecast the visible consequences of a positive post-replacement damage packet (CR 120.4b).</summary>
internal static class WatchedDamageValue
{
    internal readonly record struct Cost(int Life, bool DestroysDealer, bool DestroysRecipient = false,
        double Board = 0, int Poison = 0);

    internal static bool DestroysDamaged(Permanent dealer, Permanent recipient, int amount)
    {
        if (amount <= 0 || dealer.Controller is not { } you || recipient.Controller?.Game?.Services.Triggers.HasWatchedDamage != true
            || DamageFunnel.IntentFor(recipient, amount, dealer, combat: true) is not { } hit) return false;
        return Preview(you, hit) is { } dealt && dealt.Target == recipient && For(you, dealt).DestroysRecipient;
    }

    internal static DamageIntent? Preview(Player actor, DamageIntent hit, DamageProposal? proposal = null) =>
        actor.Replacements is { } bus ? bus.PreviewSingleDamage(hit, proposal) : hit;

    internal static Cost AfterDamage(Player actor, Permanent dealer, object recipient, int amount) =>
        amount > 0 && DamageFunnel.IntentFor(recipient, amount, dealer, combat: true) is { } hit ? For(actor, hit) : default;

    internal static bool DestroysAfterDamage(Permanent dealer, Permanent recipient, int amount) =>
        dealer.Controller is { } you && you.Game?.Services.Triggers.HasWatchedDamage == true
        && AfterDamage(you, dealer, recipient, amount).DestroysRecipient;

    internal static Cost For(Player actor, DamageIntent hit)
    {
        if (hit.Target is not { } target || hit.Amount <= 0
            || actor.Game?.Services.Triggers is not { HasWatchedDamage: true } manager) return default;
        var packet = WatchedDamageHit.Of(target, hit.Source, hit.SourceInfo, hit.Amount, hit.IsCombatDamage);
        WatchedSubjectMatches dealers = default;
        WatchedSubjectMatches recipients = default;
        var life = 0;
        var destroyDealer = false;
        var destroyRecipient = false;
        var board = 0.0;
        var poison = 0;
        foreach (var ability in manager.DamageWatchesOf(hit.Source))
        {
            if (ability.Definition is not { When: TriggerDef.WatchedDamage rule } frame
                || ability.Source is not Permanent { IsPresentOnBattlefield: true } source
                || ability.ControllerNow() is not { HasLost: false } controller
                || !ability.IsActiveFace() || !source.EffectiveAbilities.Contains(ability)
                || hit.Amount < rule.Minimum || !rule.Matches(packet, source, controller, ref dealers, ref recipients)) continue;

            var named = rule.NamedPermanent is null ? null : rule.NamesRecipient ? target : hit.Source;
            var namedPlayer = rule.NamesPlayer ? target as Player : rule.NamesDealerController ? hit.SourceController : null;
            var amount = hit.Amount;
            if (frame.If is { } condition && (condition is not ConditionDef.GraveyardCount graveyard
                || !graveyard.Meets(new LiveScope(source, controller, source.ActiveEffects)))) continue;
            if (frame.Targets.Count > 0)
            {
                if (namedPlayer is not null)
                    board -= Side(controller) * TargetedBenefit(frame, source, controller, namedPlayer, amount);
                continue;
            }
            if (rule.By.Kind == DamageSubjectKind.Self)
            {
                var worth = new AttackInstructionWorth(actor, controller, hit.SourceController, null, namedPlayer,
                    hit.Source as Permanent, frame.Optional);
                board -= UntargetedBenefit(frame.Effect, worth, amount);
            }
            if (!frame.Optional)
            {
                var cost = frame.Effect.WatchedDamageLifeCost(actor, controller, (named as Permanent)?.Controller, namedPlayer, amount);
                // The ability's own damage meets the replacements too (CR 614-616).
                life += cost > 0 && frame.Effect is EffectDef.DealDamage dealt
                    ? StandingDamageForecast.ToPlayer(actor,
                        dealt.Dealer is Affected.TriggeringPermanent && named is Permanent itself ? itself : source, cost)
                    : cost;
                if (named is Permanent permanent && !CombatAbilities.HasIndestructible(permanent)
                    && (frame.Effect is EffectDef.Destroy { Who: Affected.TriggeringPermanent }
                        || frame.Effect is EffectDef.DealDamage
                            { Recipient: Affected.TriggeringPermanent, Amount: QuantityDef.TriggeringEventAmount }
                            && permanent.IsEffectivelyCreature()
                            && amount + permanent.MarkedDamage >= permanent.GetEffectiveToughness()))
                {
                    destroyDealer |= named == hit.Source;
                    destroyRecipient |= named == target;
                }
                if (frame.Effect is EffectDef.ReturnToOwnersHand { Who: Affected.TriggeringPermanent }
                    && named is Permanent { Controller: { } owner } returned)
                    board += Side(owner) * SacrificeTradePolicy.Value(returned);
                if (frame.Effect is EffectDef.PlayersDiscard { Who: Drawers.TriggeringPlayer, UnlessKind: null } discard
                    && namedPlayer is not null && rule.By.Kind != DamageSubjectKind.Self)
                    board -= DiscardWorth.For(actor, namedPlayer, discard.EstimatedCount);
                if (frame.Effect is EffectDef.PutCounters { Who: Affected.TriggeringPlayer, Counter: var counter } counters
                    && counter == CounterType.Poison && namedPlayer is not null)
                {
                    var added = CombatHitBlockValue.PoisonArriving(namedPlayer, counters.Count, controller);
                    if (namedPlayer == actor) poison += added;
                    else if (Side(namedPlayer) < 0 && added > 0)
                        board -= namedPlayer.PoisonCounters + added >= Player.LethalPoisonCounters ? SacrificeGain.Win : 2 * added;
                }
            }
            if (frame.Effect is EffectDef.CreateCreatureTokens { Count: QuantityDef.TriggeringEventAmount } tokens
                && (tokens.Creator == TokenCreator.ItsController ? (named as Permanent)?.Controller : controller) is { } creator)
                board -= Side(creator) * TokenTriggerValue.CountedPoints(tokens, creator, amount);
            if (frame.Effect is EffectDef.PutCountedCounters { Who: Affected.ThisObject, Count: QuantityDef.TriggeringEventAmount } counted
                && counted.Counter == CounterType.PlusOnePlusOne)
                board -= Side(controller) * CounterPlacementWorth.Project(source, controller,
                    new(counted.Who, counted.Counter, amount));
        }
        return new(life, destroyDealer, destroyRecipient, board, poison);

        int Side(Player seat) => ContextOpponents.AreOpposed(actor, seat) ? -1 : 1;
    }

    private static int UntargetedBenefit(EffectDef effect, in AttackInstructionWorth worth, int damage) =>
        effect switch
        {
            EffectDef.Draw { Count: QuantityDef.TriggeringEventAmount } =>
                CombatHitValue.DrawWorth(worth.Actor, worth.Controller, damage, worth.Optional),
            EffectDef.DrawIfYouDoDiscard { Drawing.Count: QuantityDef.Fixed draw } =>
                CombatHitValue.DrawWorth(worth.Actor, worth.Controller, draw.Value, worth.Optional) / 3,
            EffectDef.Discard => -worth.ForController(CreatureSacrificeActivationPolicy.PointsPerCard * 2 / 3),
            EffectDef.Instructions steps => SequenceBenefit(steps.Steps, worth, damage),
            EffectDef.PlayerSacrifices { Who: Drawers.You, What: ObjectFilter.HasCardType { Type: CardType.Land } } =>
                -worth.ForController(worth.Controller.Zones.Battlefield.CardsView.OfType<Permanent>()
                    .Where(land => CurrentCharacteristics.HasType(land, CardType.Land))
                    .Select(SacrificeTradePolicy.CostOfGivingUp).DefaultIfEmpty(0).Min()),
            EffectDef.DiscardThenDrawThatMany { Who: Drawers.TriggeringPlayer } when worth.NamedPlayer is { } redrawing =>
                RedrawWorth(worth.Actor, redrawing, redrawing.Zones.Hand.Count, redrawing.Zones.Hand.Count),
            EffectDef.DiscardThenDraw { DamagedPlayer: not null, Then.Count: QuantityDef.Fixed count }
                when worth.NamedPlayer is { } redrawing && redrawing.Zones.Hand.Count > 0 =>
                RedrawWorth(worth.Actor, redrawing, 1, count.Value),
            _ => effect.AttackInstructionValue(worth),
        };

    private static int RedrawWorth(Player actor, Player recipient, int discards, int draws) =>
        CreatureSacrificeActivationPolicy.PointsPerCard * DiscardWorth.For(actor, recipient, discards)
        + CombatHitValue.DrawWorth(actor, recipient, draws, optional: false);

    private static int SequenceBenefit(IEnumerable<EffectDef> steps, in AttackInstructionWorth worth, int amount)
    {
        var result = 0;
        foreach (var step in steps) result += UntargetedBenefit(step, worth, amount);
        return worth.Optional ? worth.ForController(Math.Max(0, worth.ForController(result))) : result;
    }

    private static int TargetedBenefit(TriggeredAbilityDef frame, Permanent source, Player controller, Player named, int amount)
    {
        if (frame.Targets is not [var target] || controller.Game is not { } game) return 0;
        var view = new GameContext(controller, game.Players, game.Services.Effects.ActivePlayer ?? controller, game.TurnNumber, game.CurrentStep, game.Services.Stack);
        var candidates = TargetEvaluator.Candidates(target, view, new TargetChooser(controller, source) { ThatPlayer = named });
        if (candidates.Count == 0) return 0;
        var best = int.MinValue;
        foreach (var candidate in candidates)
        {
            var value = frame.Effect switch
            {
                EffectDef.PlayersDraw { Who: Drawers.Target, Count: QuantityDef.Fixed count } when candidate is Player drawer =>
                    CombatHitValue.DrawWorth(controller, drawer, count.Value, frame.Optional),
                _ when candidate is Permanent permanent => PermanentBenefit(frame.Effect, view, permanent, source, amount),
                _ => frame.Effect.CombatHitTargetValue(candidate, controller) ?? 0,
            };
            best = Math.Max(best, value);
        }
        return frame.Optional ? Math.Max(0, best) : best;
    }

    private static int PermanentBenefit(EffectDef effect, GameContext view, Permanent target, Permanent source, int dealt)
    {
        var sign = target.Controller is { } seat && ContextOpponents.AreOpposed(view.Self, seat) ? 1 : -1;
        return effect switch
        {
            EffectDef.ReturnToOwnersHand => WatchedDamageTargets.GivesOpponentAnotherEntry(view, target)
                ? -1 : sign * SacrificeTradePolicy.Value(target),
            EffectDef.DoesNotUntapNextStep => sign * 2,
            EffectDef.DealDamage { Amount: QuantityDef.TriggeringEventAmount or QuantityDef.Fixed } damage =>
                DamageTargetValue(damage, view.Self, source, target, dealt, sign),
            _ => effect.CombatHitTargetValue(target, view.Self) ?? 0,
        };
    }

    private static int DamageTargetValue(EffectDef.DealDamage damage, Player controller, Permanent source,
        Permanent target, int dealt, int sign)
    {
        var arrives = StandingDamageForecast.Arriving(controller.Replacements, target,
            damage.Amount is QuantityDef.Fixed fixedAmount ? fixedAmount.Value : dealt, source);
        return arrives > 0 && TargetedDamageActivationPolicy.Fells(target, arrives, CombatAbilities.HasDeathtouch(source))
            ? sign * SacrificeTradePolicy.Value(target) : 0;
    }
}
