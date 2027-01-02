using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Targeting;

namespace Majik.Core.Players.Agents;

/// <summary>Public damage forecast from the creature that deals it or the object the player would give up.</summary>
internal static class ObjectAmountWorth
{
    internal static int? SacrificeAmount(EffectDef effect, Permanent fodder) =>
        (effect is EffectDef.WhereX bound ? bound.Amount : (effect as EffectDef.DealDamage)?.Amount)
            ?.ForecastOnPayment(fodder) is { } amount ? Math.Max(0, amount) : null;

    internal static bool IsDamagePair(EffectDef? effect) => effect is EffectDef.DealDamage
    {
        Dealer: Affected.Target { Slot: 0 }, Amount: QuantityDef.TargetPower { Slot: 0 }, Recipient: Affected.Target { Slot: 1 },
    };

    internal static bool HoldsDamagePair(GameContext game, ICard source, SpellDefinition spell)
    {
        if (!IsDamagePair(spell.Effect) || spell.TargetRequests is not [var dealer, var recipient]) return false;
        var chooser = new TargetChooser(game.Self, source, SourceIsSpell: true);
        return BestDealer(game.Self, TargetEvaluator.Candidates(dealer.Spec, game, chooser),
            TargetEvaluator.Candidates(recipient.Spec, game, chooser), recipient.DistinctFromRequest == 0) is null;
    }

    internal static Permanent? BestDealer(Player you, IReadOnlyList<object> dealers, IReadOnlyList<object> recipients,
        bool mustBeAnother)
    {
        var best = (Dealer: (Permanent?)null, Value: 0);
        foreach (var candidate in dealers.OfType<Permanent>())
        {
            var worth = Damage(you, candidate, candidate.GetEffectivePower(), recipients, out _,
                mustBeAnother ? candidate : null);
            if (worth > best.Value) best = (candidate, worth);
        }
        return best.Dealer;
    }

    /// <summary>The request as its firing asks it: damage or life change whose amount is known shows that amount.</summary>
    internal static TargetRequest ForTrigger(TriggeredAbility firing, TargetRequest request)
    {
        if (request.Effect is EffectDef.GainLife { Who: Drawers.Target } gain
            && AmountForecast.OnFiring(gain.Amount, firing) is { } healing)
            return request with { Effect = gain with { Amount = new QuantityDef.Fixed(Math.Max(0, healing)) } };
        if (request.Effect is EffectDef.LoseLife { Who: LifeLosers.Target, Amount: var lost } loss
            && AmountForecast.OnFiring(lost, firing) is { } life)
            return request with { Effect = new EffectDef.LoseLife(LifeLosers.Target, new QuantityDef.Fixed(Math.Max(0, life)), loss.Slot) };
        if (request.Effect is not EffectDef.DealDamage { Recipient: Affected.Target } damage
            || firing.Source is not Card source || AmountForecast.OnFiring(damage.Amount, firing) is not { } amount) return request;

        var (dealer, reference) = damage.Dealer is Affected.TriggeringPermanent && firing.TriggeringObject is { } creature
            ? (creature.Card, creature.Object) : (source, firing.SourceObject ?? source.Ref);
        return DamageSourceInfo.Of(dealer, reference) is { } traits
            ? new BotPolicies.ObjectDamageAmountTargetRequest(request, dealer, traits, amount) : request;
    }

    internal static int Damage(Player you, ICard dealer, int amount, IReadOnlyList<object> candidates, out object? aim,
        Permanent? excluded = null)
    {
        aim = CountedDamageWorth.Best(you, dealer, amount, candidates, excluded: excluded);
        return aim switch
        {
            Player player => LifeLossWorth.For(you, player, amount),
            Permanent permanent => SacrificeTradePolicy.Value(permanent),
            _ => 0,
        };
    }
}
