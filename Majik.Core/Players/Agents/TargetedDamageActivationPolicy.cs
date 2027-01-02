using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.CardText.Families;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Players.Agents.BotPolicies;
using Majik.Core.Targeting;

namespace Majik.Core.Players.Agents;

/// <summary>
/// When a bot activates an ability whose whole effect is damage to one chosen target (CR 115.4, 120), and what it aims it at,
/// shared by every bot. A surviving friendly creature can be worth a hit for its damage-received reward (CR 603.2c).
/// An ability that sacrifices its source, or
/// takes the counter that keeps it alive, is used only when it takes an opponent out or fells a permanent worth at least
/// what is given up, unless the source is leaving anyway; one that discards a card, likewise, unless the card is a land the
/// hand does not need (<see cref="DiscardCostPolicy"/>). A cost that sacrifices a chosen permanent is weighed by <see cref="CreatureSacrificeActivationPolicy"/>. Not a rule of the
/// game: activating stays legal (CR 602.2), only the bot does not propose it.
/// </summary>
public static class TargetedDamageActivationPolicy
{
    /// <summary>False when <paramref name="ability"/> is judged here and nothing of an opponent's is worth it now.</summary>
    public static bool WorthActivating(IActivatedAbility ability, GameContext game)
    {
        ArgumentNullException.ThrowIfNull(ability);
        ArgumentNullException.ThrowIfNull(game);
        if (Judged(ability) is not { } judged) return true;
        // Asked of every ability a bot is offered: an opponent to hit for nothing given up needs no look at the board.
        if (judged.Frame.Effect.CountedDamage() is not null
            || WatchesPlayerHits(game.Self, judged.Source)
            || StandingDamageForecast.Active(game.Self)
            || judged.Frame.Effect is EffectDef.DealDamage { Amount: QuantityDef.SourcePower or QuantityDef.SourceToughness })
            return Choice(judged.Frame, judged.Ability, judged.Source, game) is not null;
        var aimed = judged.Frame.Targets[0];
        if (SourceDamagePhrase.MayBeAPlayer(aimed) && GivenUp(judged.Frame, judged.Ability, judged.Source, game.Self) is null)
        {
            object[] opponents = [.. game.AllPlayers.Where(p => !ReferenceEquals(p, game.Self) && !p.HasLost)];
            if (TargetEvaluator.Candidates(aimed, game, new TargetChooser(game.Self, judged.Source), announcement: false, opponents).Count > 0)
                return true;
        }

        return Choice(judged.Frame, judged.Ability, judged.Source, game) is not null;
    }

    /// <summary>Whether <see cref="WorthActivating"/> weighs what <paramref name="ability"/> gives up.</summary>
    internal static bool Judges(IActivatedAbility ability) => Judged(ability) is not null;

    /// <summary>What the bot must target for <paramref name="action"/> to buy what it was judged by, or null.</summary>
    public static object? AimOf(PriorityAction? action, GameContext game)
    {
        ArgumentNullException.ThrowIfNull(game);
        return action is PriorityAction.ActivateAbility a && Judged(a.Ability) is { } judged
            ? Choice(judged.Frame, judged.Ability, judged.Source, game) : null;
    }

    /// <summary>Whether the frame is such damage: one target and no other effect.</summary>
    private static bool Deals(ActivatedAbilityDef frame) =>
        frame.Targets.Count == 1 && (frame.Effect.CountedDamage() ?? frame.Effect)
            is EffectDef.DealDamage { Recipient: Affected.Target, Players: DamagedPlayers.None, Dealer: null };

    private static (ActivatedAbilityDef Frame, ActivatedAbility Ability, ICard Source)? Judged(IActivatedAbility ability) =>
        ability is ActivatedAbility { Definition: ActivatedAbilityDef frame, Source: ICard source } concrete && Deals(frame)
            && !ability.Costs.OfType<Costs.ISacrificeChoiceCost>().Any()
            ? (frame, concrete, source) : null;

    private static object? Choice(ActivatedAbilityDef frame, ActivatedAbility ability, ICard source, GameContext game)
    {
        var givenUp = GivenUp(frame, ability, source, game.Self);
        if (frame.Effect.CountedDamage() is not null
            || frame.Effect is EffectDef.DealDamage { Amount: QuantityDef.SourcePower or QuantityDef.SourceToughness })
        {
            var counted = InstructionWorth.DamageAmount(frame.Effect, game.Self, source: source as Permanent,
                sacrificesSource: frame.Costs.Any(cost => cost is CostDef.SacrificeSelf));
            return counted is > 0 ? CountedDamageWorth.Best(game.Self, source, counted.Value,
                TargetEvaluator.Candidates(frame.Targets[0], game, new TargetChooser(game.Self, source)), givenUp) : null;
        }

        var amount = ((EffectDef.DealDamage)frame.Effect).Amount is QuantityDef.Fixed number ? number.Value : (int?)null;
        if (amount is > 0 && WatchesPlayerHits(game.Self, source))
            return CountedDamageWorth.Best(game.Self, source, amount.Value,
                TargetEvaluator.Candidates(frame.Targets[0], game, new TargetChooser(game.Self, source)), givenUp);
        var lethalTouch = source is Permanent touch && CombatAbilities.HasDeathtouch(touch);
        var candidates = TargetEvaluator.Candidates(frame.Targets[0], game, new TargetChooser(game.Self, source));
        var bus = game.Self.Replacements;
        var forecast = amount is { } assigned && bus?.Has<Effects.DamageIntent>() == true
            ? candidates.ToDictionary(target => target, target => StandingDamageForecast.Arriving(bus, target, assigned, source))
            : null;
        var theirs = candidates.Where(target => forecast is null || forecast[target] > 0)
            .Where(o => o switch
            {
                Player p => !ReferenceEquals(p, game.Self) && !p.HasLost,
                Permanent p => !ReferenceEquals(p.Controller, game.Self) && !SacrificeSituation.IsDoomed(p),
                _ => false,
            })
            .ToList();

        // The opponents it may target, the greatest threat first.
        var opponents = OpponentThreat.Rank(game, game.Self).Where(r => theirs.Contains(r.Opponent)).ToList();

        if (amount is { } n)
        {
            var lethal = opponents.FindIndex(r => r.Opponent.LifeTotal <= Arrives(r.Opponent));
            if (lethal >= 0) return opponents[lethal].Opponent;
            var felled = theirs.OfType<Permanent>().Where(p => Fells(p, Arrives(p), lethalTouch)
                && !LosesOnDeath(p)).MaxBy(SacrificeTradePolicy.Value);
            if (felled is not null && (givenUp is not { } price || SacrificeTradePolicy.Value(felled) >= price)) return felled;
            if (givenUp is null && SpeedChoices.CanAdvance(game.Self))
                foreach (var threat in opponents)
                    if (forecast is null
                        ? SpeedChoices.CanAdvanceWithDamage(game.Self, source, threat.Opponent, n)
                        : SpeedChoices.CanAdvanceAfterDamage(threat.Opponent, Arrives(threat.Opponent))) return threat.Opponent;

            // CR 603.4, 704.5b. The proposed shot itself may qualify the victim for a mandatory draw.
            bool LosesOnDeath(Permanent victim) => source is Permanent dealer
                && game.Self.Game?.Services.Triggers is { HasDamageDepartures: true } triggers
                && triggers.WatchedDeparture(victim, game.Self,
                    exchange: new([new(dealer, victim, Arrives(victim), false)])).LosesGame();

            int Arrives(object candidate) => forecast?.GetValueOrDefault(candidate) ?? n;
        }

        // The source, or the card, is worth more than damage that takes nothing with it. An X is chosen after the judgement, so a
        // sacrificing X ability is held until the source is leaving.
        if (givenUp is not null) return null;
        if (amount is > 0 && DamageReceivedWorth.CanMatter(game.Self)
            && RewardingFriendlyTarget(candidates, game.Self, source, amount.Value) is { } friendly) return friendly;
        if (opponents is [var greatest, ..]) return greatest.Opponent;
        return (object?)theirs.OfType<Permanent>().FirstOrDefault(p => CurrentCharacteristics.HasType(p, CardType.Planeswalker));
    }

    private static bool WatchesPlayerHits(Player player, ICard source)
    {
        if (player.Game?.Services.Triggers is not { HasWatchedDamage: true } manager) return false;
        foreach (var watcher in manager.DamageWatchesOf(source))
        {
            if (watcher.Definition?.When is not TriggerDef.WatchedDamage { To.Kind: DamageSubjectKind.Player } damage)
                continue;
            if (damage.By.Kind == DamageSubjectKind.Self ? ReferenceEquals(watcher.Source, source)
                : damage.By.Host is null || ReferenceEquals((watcher.Source as Permanent)?.AttachedTo, source))
                return true;
        }
        return false;
    }

    private static Permanent? RewardingFriendlyTarget(IReadOnlyList<object> candidates, Player self, ICard source, int amount)
    {
        var bestReward = (double)amount;
        Permanent? best = null;
        foreach (var candidate in candidates)
        {
            if (candidate is not Permanent creature || creature.Controller != self
                || SacrificeSituation.IsDoomed(creature) || MoreDamageMayCome(creature, source, self)) continue;
            var reward = DamageReceivedWorth.OfSurvivedHit(creature, source, amount);
            if (reward <= bestReward) continue;
            best = creature;
            bestReward = reward;
        }
        return best;
    }

    // The forecast is one hit on the board as it is. In a fight still to be settled, or with something else on the stack, the
    // same creature may be dealt more (CR 510.2, 608.2), so the bot waits with its own.
    private static bool MoreDamageMayCome(Permanent creature, ICard source, Player self)
    {
        if (self.Game is not { } game) return false;
        if (game.Combat is { CombatDamageDealt: false } combat && combat.IsAttackingOrBlocking(creature)) return true;
        // The ability being aimed may be on the stack already, with no target yet (CR 602.2a, 602.2b).
        foreach (var entry in game.Services.Stack.GetAll())
            if (entry is not ActivatedAbility own || !ReferenceEquals(own.Source, source) || own.ChosenTargets.Any(slot => slot.Count > 0))
                return true;
        return false;
    }

    // What the costs give up beside mana, a tap and counters, in SacrificeTradePolicy points; null for nothing: the source,
    // sacrificed or dying of the counters it loses, unless it is leaving anyway, and a card, unless it is a land the
    // hand does not need.
    private static int? GivenUp(ActivatedAbilityDef frame, ActivatedAbility ability, ICard source, Player self)
    {
        int? price = null;
        if (source is Permanent leaving
            && frame.Costs.Any(c => c is CostDef.SacrificeSelf || c is CostDef.RemoveCounters counters && counters.TakesItsSource(leaving))
            && !SacrificeSituation.IsDoomed(leaving))
            price = SacrificeTradePolicy.CostOfGivingUp(leaving);
        if (ability.Costs.OfType<Costs.IChooseCardToDiscardCost>().FirstOrDefault()?.EligibleDiscards(self) is { Count: > 0 } hand
            && !DiscardCostPolicy.IsSurplusLand(self, DiscardCostPolicy.Choose(self, hand)))
            price = (price ?? 0) + CreatureSacrificeActivationPolicy.PointsPerCard;
        return price;
    }

    // CR 704.5g, 704.5h, 704.5i: what that much damage from this source puts into a graveyard.
    internal static bool Fells(Permanent permanent, int amount, bool deathtouch)
    {
        if (CurrentCharacteristics.HasType(permanent, CardType.Planeswalker))
            return permanent.Counters.Count(CounterType.Loyalty) <= amount;
        return permanent.IsEffectivelyCreature() && !CombatAbilities.HasIndestructible(permanent)
            && (deathtouch || permanent.GetEffectiveToughness() - permanent.MarkedDamage <= amount);
    }
}
