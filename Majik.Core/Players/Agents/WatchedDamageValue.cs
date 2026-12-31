using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Players.Agents.BotPolicies;
using Majik.Core.Definitions;
using Majik.Core.Effects;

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
        foreach (var ability in manager.WatchedDamage)
        {
            if (ability.Definition is not { If: null, Targets.Count: 0, When: TriggerDef.WatchedDamage rule } frame
                || ability.Source is not Permanent { IsPresentOnBattlefield: true } source
                || ability.ControllerNow() is not { HasLost: false } controller
                || !ability.IsActiveFace() || !source.EffectiveAbilities.Contains(ability)
                || hit.Amount < rule.Minimum || !rule.Matches(packet, source, controller, ref dealers, ref recipients)) continue;

            var named = rule.NamedPermanent is null ? null : rule.NamesRecipient ? target : hit.Source;
            var namedPlayer = rule.NamesPlayer ? target as Player : rule.NamesDealerController ? hit.SourceController : null;
            var amount = hit.Amount;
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
                    && namedPlayer is not null)
                    board -= DiscardWorth.For(actor, namedPlayer, discard.EstimatedCount);
                if (frame.Effect is EffectDef.PutCounters { Who: Affected.TriggeringPlayer, Counter: var counter } counters
                    && counter == CounterType.Poison && namedPlayer == actor)
                    poison += counters.Count;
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
}
