using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Players.Agents.BotPolicies;

namespace Majik.Core.Players.Agents;

/// <summary>Values a search for something other than a land before paying for it, using only the library size and public
/// search restrictions. A land search keeps the bots' ramp and mana-fixing rules.</summary>
internal static class SearchWorth
{
    internal static int Gain(Player player, EffectDef.SearchForLands search)
    {
        var limit = player.Game?.Services.Effects.LibrarySearchLimit(player) ?? int.MaxValue;
        var reachable = Math.Min(limit, player.Zones.Library.Count);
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
