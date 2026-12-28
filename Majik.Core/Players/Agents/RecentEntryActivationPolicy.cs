using Majik.Core.Cards;
using Majik.Core.CardText.Families;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Layers;

namespace Majik.Core.Players.Agents;

/// <summary>Use only the public battlefield to judge a draw based on recent entries.</summary>
internal static class RecentEntryActivationPolicy
{
    internal static bool HelpsRecentTarget(TargetRequest request, EffectDef? effect) =>
        EntryHistoryPhrase.HasRelativeClause(request.Description)
        && effect is EffectDef.PutCounters { Who: Affected.Target target, Count: > 0 } counters
        && counters.Counter == CounterType.PlusOnePlusOne && target.Slot == (request.PrintedSlot ?? request.RequirementIndex);

    internal static bool ShouldDraw(GameContext game, object source, Quantity.CountOf count, int multiplier)
    {
        if (!game.Stack.IsEmpty || !Primitives.Fx.MayChooseToDraw(game.Self, 1)) return false;
        var scope = new LiveScope(source as Permanent, game.Self, game.Self.Game?.Services.Effects);
        var cards = (long)LiveDefinition.Evaluate(count, scope) * multiplier;
        // Leave a card for the next mandatory draw (CR 504.1, 704.5b).
        return cards > 0 && (cards < game.Self.Zones.Library.Count
            || game.Self.Replacements?.SavesFromEmptyLibrary(game.Self) == true);
    }
}
