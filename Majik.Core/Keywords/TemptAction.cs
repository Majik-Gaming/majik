using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Decisions;
using Majik.Core.Players;
using Majik.Core.Players.Agents.BotPolicies;
using Majik.Core.Primitives;

namespace Majik.Core.Keywords;

/// <summary>CR 701.54a–d. Advance the emblem, choose a creature if possible, and announce completion.</summary>
internal static class TemptAction
{
    internal static async ValueTask RunAsync(Player player, ResolutionContext resolution,
        Func<Player, Permanent?>? overrideChoice = null, TriggerManager? triggers = null,
        Func<IReadOnlyList<Player>>? allPlayers = null)
    {
        if (!player.IsInGame) return;
        var ring = player.StartRingTemptation(ResolvingGame.EventBus(resolution, player.Bus),
            ResolvingGame.Triggers(resolution, triggers ?? player.Game?.Services.Triggers), allPlayers);

        var creatures = Candidates(player);
        var chosen = creatures.Count switch
        {
            0 => null,
            1 => creatures[0],
            _ => overrideChoice?.Invoke(player) ?? await ChooseAsync(player, resolution, creatures).ConfigureAwait(false),
        };

        if (!player.IsInGame) return;
        if (chosen is not { IsPresentOnBattlefield: true } || chosen.Controller != player || !chosen.IsEffectivelyCreature())
            chosen = creatures.Count == 0 ? null : Candidates(player).FirstOrDefault();
        ring.FinishTemptation(chosen);
    }

    internal static IEnumerable<Permanent> Creatures(Player player) =>
        player.Zones.Battlefield.GetCards().OfType<Permanent>().Where(creature =>
            creature.IsPresentOnBattlefield && creature.Controller == player && creature.IsEffectivelyCreature());

    private static List<Permanent> Candidates(Player player) => Creatures(player).ToList();

    private static async ValueTask<Permanent?> ChooseAsync(Player player, ResolutionContext resolution, List<Permanent> creatures)
    {
        if (resolution.DecisionsOf(player) is not { } decisions) return creatures[0];
        return await decisions.Ask(Question(creatures), resolution.Ct).ConfigureAwait(false) as Permanent;

        ChooseOne<ICard> Question(IReadOnlyList<Permanent> choices) => new(player,
            resolution.ForObject(new RingChoices.Offer { View = resolution.Game?.AsSeenBy(player) }), choices)
        {
            RebuildAfterDeparture = _ => player.IsInGame && Candidates(player) is { Count: > 0 } left ? Question(left) : null,
        };
    }
}
