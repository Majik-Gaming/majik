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
        (effect is EffectDef.WhereX bound ? bound.Amount : (effect as EffectDef.DealDamage)?.Amount) switch
        {
            QuantityDef.SacrificedPower => Math.Max(0, fodder.GetEffectivePower()),
            QuantityDef.SacrificedManaValue => fodder.GetEffectiveManaValue(),
            _ => null,
        };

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

    internal static TargetRequest ForTrigger(TriggeredAbility firing, TargetRequest request)
    {
        if (request.Effect is not EffectDef.DealDamage { Recipient: Affected.Target, Amount: var quantity }
            || firing.Source is not Card source) return request;

        var (dealer, reference) = (source, firing.SourceObject ?? source.Ref);
        int? amount;
        switch (quantity)
        {
            case QuantityDef.SourcePower:
                amount = ObjectViews.EntrantBodyOf(source, reference).Power;
                break;
            case QuantityDef.SourceToughness:
                amount = ObjectViews.EntrantBodyOf(source, reference).Toughness;
                break;
            case QuantityDef.TriggeringSpellManaValue:
                amount = firing.TriggeringSpellManaValue;
                break;
            case QuantityDef.TriggeringCreaturePower when firing.TriggeringObject is { } creature:
                (dealer, reference) = (creature.Card, creature.Object);
                amount = creature.BattlefieldBody.Power;
                break;
            default:
                return request;
        }
        return amount is { } number && DamageSourceInfo.Of(dealer, reference) is { } traits
            ? new BotPolicies.ObjectDamageAmountTargetRequest(request, dealer, traits, number) : request;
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
