using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Game;

namespace Majik.Core.Players.Agents.BotPolicies;

/// <summary>What the watchers on the battlefield do when the asking player aims at one object (CR 603.2): whether the
/// object leaves, the toughness it gets first, and what the aim is worth and costs that player.</summary>
internal readonly record struct AimPrice(bool Loses, int Toughness, int Gain, int Harm);

internal static class AimForecast
{
    /// <param name="spell">The spell being aimed; null for an ability.</param>
    internal static AimPrice Of(GameContext game, object candidate, ICard? spell)
    {
        var you = game.Self;
        var (loses, toughness, gain, harm) = (false, 0, 0, 0);
        var players = game.AllPlayers;
        for (var p = 0; p < players.Count; p++)
        {
            var battlefield = players[p].Zones.Battlefield.CardsView;
            for (var c = 0; c < battlefield.Count; c++)
            {
                if (battlefield[c] is not Permanent { IsPresentOnBattlefield: true } watcher) continue;
                var abilities = watcher.Abilities;
                for (var a = 0; a < abilities.Count; a++)
                {
                    if (abilities[a] is not TriggeredAbility { Definition: { If: null, When: TriggerDef.BecomesTarget when } words }
                        || !PermanentsBecomeTargetsCondition.WouldTake(when, you, spell, watcher, candidate,
                            watcher.Controller!)) continue;
                    var side = ContextOpponents.AreOpposed(you, watcher.Controller!) ? -1 : 1;
                    switch (words.Effect)
                    {
                        // An optional return is the watcher's controller's to use, never a loss they must take.
                        case EffectDef.Destroy { Who: Affected.TriggeringPermanent }
                            when !CombatAbilities.HasIndestructible((Permanent)candidate):
                        case EffectDef.Exile { Who: Affected.TriggeringPermanent }:
                        case EffectDef.ReturnToOwnersHand { Who: Affected.TriggeringPermanent } when !words.Optional:
                            loses = true;
                            break;
                        case EffectDef.ModifyPt { Toughness: QuantityDef.Fixed { Value: var more } }:
                            toughness += more;
                            break;
                        case EffectDef.Draw or EffectDef.CreateCreatureTokens or EffectDef.PutCounters:
                            gain += side;
                            break;
                        case EffectDef.DealDamage { Recipient: Affected.TriggeringPlayer, Amount: QuantityDef.Fixed damage }
                            when side < 0:
                            harm += damage.Value;
                            break;
                    }
                }
            }
        }
        return new(loses, toughness, gain, harm);
    }

    /// <summary>The spell the request chooses targets for; null for an ability.</summary>
    internal static ICard? SpellBeingAimed(GameContext game, TargetRequest request) =>
        HoldOwnSourceSacrificeCast.IsSpellTarget(game, request)
            ? game.Stack.BeingCast.LastOrDefault(cast => cast.Caster == game.Self)?.Card : null;

    /// <summary>A tie-break between targets that are worth about the same: a card is worth more than a point of life.</summary>
    internal static double Points(AimPrice price) => price.Gain * 8 - price.Harm * 4;

    /// <summary>An aim the asking player should make only if nothing else can be chosen: it costs them their own object or
    /// their last life, or the damage no longer kills the opposing creature it was meant for.</summary>
    internal static bool Ruins(GameContext game, object candidate, AimPrice price, int damage)
    {
        if (price.Harm >= game.Self.LifeTotal) return true;
        if (candidate is not Permanent permanent) return false;
        if (permanent.Controller == game.Self) return price.Loses;
        var left = permanent.GetEffectiveToughness() - permanent.MarkedDamage;
        return price.Toughness > 0 && permanent.IsEffectivelyCreature() && damage >= left && damage < left + price.Toughness;
    }
}
