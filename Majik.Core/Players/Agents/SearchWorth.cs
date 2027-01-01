using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Players.Agents.BotPolicies;
using Majik.Core.Targeting;

namespace Majik.Core.Players.Agents;

/// <summary>Values a search for something other than a land before paying for it, using only the library size, public
/// search restrictions and what the searcher knows of their own deck (CR 401.2). A land search keeps the bots' ramp and
/// mana-fixing rules.</summary>
internal static class SearchWorth
{
    internal static int Gain(Player player, EffectDef.SearchForLands search)
    {
        var limit = player.Game?.Services.Effects.LibrarySearchLimit(player) ?? int.MaxValue;
        var reachable = Math.Min(limit, player.Zones.Library.Count);
        // A card of that name that the searcher can see elsewhere is not in the library.
        if (reachable > 0 && NamesIn(search.Finds) is { } names) reachable = Math.Min(reachable, SeatLibrary.MostNamed(player, names));
        if (reachable == 0) return 0;
        var perCard = search.To switch
        {
            FoundLandsGo.OntoTheBattlefield => 6,
            FoundLandsGo.OntoTheBattlefieldTapped => 5,
            _ => CreatureSacrificeActivationPolicy.PointsPerCard,
        };
        // The number of matching cards in a named search is private. An unbounded search promises an opportunity,
        // not the entire library, until its controller sees the legal cards in their search prompt.
        return (search.Count == EffectDef.SearchForLands.Unbounded ? 1 : Math.Min(reachable, search.Count)) * perCard;
    }

    private static string[]? NamesIn(ObjectFilter finds) => finds switch
    {
        ObjectFilter.HasName one => [one.Name],
        ObjectFilter.Or(ObjectFilter.HasName first, ObjectFilter.HasName second) => [first.Name, second.Name],
        _ => null,
    };

    internal static GameContext? PickView(GameContext? game, bool toBattlefield, bool qualified)
    {
        if (toBattlefield)
            return game?.ForLibraryDistribution(new Decisions.LibraryDistributionPick(false, []) { ToBattlefield = true });
        return qualified ? game?.ForQualifiedSearchPick() : game;
    }
}

internal sealed class HoldEmptyLibrarySearch() : CastHold(86, 86)
{
    internal override bool Holds(ref CastHoldQuestion cast) =>
        cast.Definition?.Effect is EffectDef.SearchForLands { Zones: Zones.SearchZones.Library } search
        && SearchWorth.Gain(cast.Self, search) == 0;
}
