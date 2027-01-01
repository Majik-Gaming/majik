using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Game;

namespace Majik.Core.Players.Agents.BotPolicies;

/// <summary>What the watchers on the battlefield do when the asking player aims at one object (CR 603.2): whether the
/// object leaves, the toughness it gets first, and what the aim is worth and costs that player.</summary>
internal readonly record struct AimPrice(bool Loses, int Toughness, int Gain, int Harm, bool IllegalOnResolution = false);

/// <summary>The watchers of one question, looked for once: with none in play a candidate costs nothing more.</summary>
internal readonly struct AimForecast
{
    private readonly Player _you;
    private readonly ICard? _spell;
    private readonly int _turn;
    private readonly bool _refusesCreatures;
    private readonly List<(Permanent Watcher, TriggeredAbilityDef Words, TriggerDef.BecomesTarget When)>? _watchers;

    /// <param name="spell">The spell being aimed; null for an ability.</param>
    internal AimForecast(GameContext game, ICard? spell)
    {
        _you = game.Self;
        _spell = spell;
        _turn = game.TurnNumber;
        var players = game.AllPlayers;
        for (var p = 0; p < players.Count; p++)
        {
            var battlefield = players[p].Zones.Battlefield.CardsView;
            for (var c = 0; c < battlefield.Count; c++)
            {
                if (battlefield[c] is not Permanent { IsPresentOnBattlefield: true } watcher) continue;
                var abilities = watcher.Abilities;
                for (var a = 0; a < abilities.Count; a++)
                    if (abilities[a] is TriggeredAbility { Definition: { If: null, When: TriggerDef.BecomesTarget when } words })
                        (_watchers ??= []).Add((watcher, words, when));
            }
        }
    }

    internal AimForecast(GameContext game, TargetRequest request) : this(game, SpellBeingAimed(game, request))
    {
        _refusesCreatures = _spell is not null && HoldRemovalThatWakesItsTarget.RefusesCreatures(request.Description);
    }

    internal AimPrice Of(object candidate)
    {
        // CR 608.2b. A second legal target can make the cast worthwhile. Prefer the one still legal after the trigger.
        if (_refusesCreatures && candidate is Permanent { Controller: { } controller } target
            && ContextOpponents.AreOpposed(_you, controller) && AwakeningCastValue.Wakes(target, _spell!))
            return new(false, 0, 0, 0, IllegalOnResolution: true);
        if (_watchers is null) return default;
        var (loses, toughness, gain, harm) = (false, 0, 0, 0);
        foreach (var (watcher, words, when) in _watchers)
        {
            if (!PermanentsBecomeTargetsCondition.WouldTake(when, _you, _spell, watcher, candidate, watcher.Controller!, _turn)) continue;
            var side = ContextOpponents.AreOpposed(_you, watcher.Controller!) ? -1 : 1;
            var price = words.Effect.PriceOfAim(candidate, ReferenceEquals(candidate, watcher), words.Optional, side);
            loses |= price.Loses;
            toughness += price.Toughness;
            gain += price.Gain;
            harm += price.Harm;
        }
        return new(loses, toughness, gain, harm);
    }

    // The spell the request chooses targets for; null for an ability.
    private static ICard? SpellBeingAimed(GameContext game, TargetRequest request) =>
        HoldOwnSourceSacrificeCast.IsSpellTarget(game, request)
            ? game.Stack.BeingCast.LastOrDefault(cast => cast.Caster == game.Self)?.Card : null;

    /// <summary>A tie-break between targets that are worth about the same: a card is worth more than a point of life.</summary>
    internal static double Points(AimPrice price) => price.Gain * 8 - price.Harm * 4;

    /// <summary>An aim the asking player should make only if nothing else can be chosen: it costs them their own object or
    /// their last life, or the damage no longer kills the opposing creature it was meant for.</summary>
    internal static bool Ruins(GameContext game, object candidate, AimPrice price, int damage)
    {
        if (price.IllegalOnResolution || price.Harm >= game.Self.LifeTotal) return true;
        if (candidate is not Permanent permanent) return false;
        if (permanent.Controller == game.Self) return price.Loses;
        var left = permanent.GetEffectiveToughness() - permanent.MarkedDamage;
        return price.Toughness > 0 && permanent.IsEffectivelyCreature() && damage >= left && damage < left + price.Toughness;
    }
}
