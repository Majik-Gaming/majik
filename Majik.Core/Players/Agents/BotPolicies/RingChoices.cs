using Majik.Core.Cards;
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
        var blockers = owner.Game?.Players.Where(player => player != owner && player.IsInGame)
            .SelectMany(TemptAction.Creatures).Where(creature => !creature.IsTapped)
            .Select(creature => (int?)creature.GetEffectivePower()).Max();
        var names = new Dictionary<string, int>(StringComparer.Ordinal);
        var oldBearer = owner.Ring?.RingBearer;
        foreach (var ally in TemptAction.Creatures(owner))
            if (ally != oldBearer && ally.GetEffectiveSupertypes().Contains(CardSupertype.Legendary))
                names[ally.GetEffectiveName()] = names.GetValueOrDefault(ally.GetEffectiveName()) + 1;

        return choices.OfType<Permanent>().MaxBy(Score);

        int Score(Permanent creature)
        {
            var legendary = creature != oldBearer && creature.GetEffectiveSupertypes().Contains(CardSupertype.Legendary);
            if (names.GetValueOrDefault(creature.GetEffectiveName()) > (legendary ? 1 : 0)) return -100;
            if (CombatAbilities.HasDefender(creature)) return -10;
            var power = creature.GetEffectivePower();
            return Math.Min(5, power) + (creature == oldBearer ? 1 : 0)
                - (creature.IsTapped ? 2 : 0) - (creature.HasSummoningSickness ? 1 : 0)
                + (blockers > power ? 5 : 0);
        }
    }

    internal static int Worth(GameContext game, Func<Permanent, bool>? givesUp)
    {
        var count = game.Self.Ring?.TemptCount ?? 0;
        if (count < 4) return 2;
        return TemptAction.Creatures(game.Self).Any(creature => creature != game.Self.Ring?.RingBearer
            && givesUp?.Invoke(creature) != true && !CombatAbilities.HasDefender(creature)) ? 1 : 0;
    }
}
