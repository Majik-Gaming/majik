using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Primitives;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Decisions;
using Majik.Core.Game;
using Majik.Core.Keywords;

namespace Majik.Core.Players.Agents.BotPolicies;

/// <summary>Choose for the emblem's reward and the attacks its restriction opens (CR 701.54c).</summary>
internal static class RingChoices
{
    internal sealed record Offer() : DecisionContext(DecisionReason.FromBattlefield, "Choose your Ring-bearer");

    internal static ICard? Best(Player owner, IReadOnlyList<ICard> choices)
    {
        var foes = owner.Game?.Players.Where(seat => seat.IsInGame && ContextOpponents.AreOpposed(owner, seat)).ToArray() ?? [];
        var blockers = foes.SelectMany(TemptAction.Creatures).Where(creature => !creature.IsTapped)
            .Select(creature => (int?)creature.GetEffectivePower()).Max();
        var oldBearer = owner.Ring?.RingBearer;
        var legends = TemptAction.Creatures(owner).OfType<Permanent>()
            .Where(ally => ally.GetEffectiveSupertypes().Contains(CardSupertype.Legendary)).ToArray();

        return choices.OfType<Permanent>().MaxBy(Score);

        int Score(Permanent creature)
        {
            if (legends.Any(ally => ally != creature && CardNames.Shared(ally, creature))) return -100;
            if (CombatAbilities.HasDefender(creature) || foes.Length > 0 && !foes.Any(foe => OpponentThreat.CanAttackSeat(creature, foe)))
                return -10;
            var power = creature.GetEffectivePower();
            return Math.Min(5, power) + (creature == oldBearer ? 1 : 0)
                - (creature.IsTapped ? 2 : 0) - (creature.HasSummoningSickness ? 1 : 0)
                + (blockers > power ? 5 : 0);
        }
    }

    internal static bool HasStage(Permanent bearer, int stage) =>
        bearer.Controller?.Ring is { } ring && ring.TemptCount >= stage && ring.IsRingBearer(bearer);

    internal static bool SpendsBlocker(Permanent attacker, Permanent blocker) =>
        HasStage(attacker, 3) && SacrificeChoice.CanSacrifice(blocker.Controller, blocker, default);

    internal static int DrawReward(Permanent bearer) =>
        HasStage(bearer, 2) && bearer.Controller!.Zones.Library.Count > 0 ? 2 : 0;

    internal static int HitLifeLoss(Permanent attacker, Player opponent, int damage) =>
        damage > 0 && HasStage(attacker, 4) && ContextOpponents.AreOpposed(attacker.Controller!, opponent)
            && opponent.Replacements?.Prohibits(new LifeLossIntent(opponent, 3)) != true ? 3 : 0;

    internal static int OpenHitLifeLoss(Permanent attacker, Player opponent, int totalDamage)
    {
        var loss = HitLifeLoss(attacker, opponent, totalDamage);
        return loss > 0 && CombatAbilities.HasDoubleStrike(attacker)
            && totalDamage > attacker.CombatDamagePower() ? 2 * loss : loss;
    }

    internal static int LifeLossToOtherOpponents(Permanent bearer, Player defender)
    {
        if (bearer.Controller is not { Game: { } game } owner) return 0;
        var damage = CombatDamageAssignment.EstimateUnblockedDamage(bearer);
        var total = 0;
        foreach (var seat in ContextOpponents.Of(game.Players, owner))
            if (seat != defender) total += OpenHitLifeLoss(bearer, seat, damage);
        return total;
    }

    internal static int Worth(GameContext game, Func<Permanent, bool>? givesUp)
    {
        var count = game.Self.Ring?.TemptCount ?? 0;
        if (count < 4) return 2;
        return TemptAction.Creatures(game.Self).Any(creature => creature != game.Self.Ring?.RingBearer
            && givesUp?.Invoke(creature) != true && !CombatAbilities.HasDefender(creature)) ? 1 : 0;
    }
}
