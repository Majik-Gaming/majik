using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Services;
using Majik.Core.Targeting;

namespace Majik.Core.Players.Agents;

/// <summary>Use the current public board to decide if an activation has an entrant it can improve.</summary>
internal static class RecentCounterActivationPolicy
{
    internal static bool CanImprove(GameContext game, object source, ZoneSelector selector, EffectDef.PutCounters instruction)
    {
        if (!game.Stack.IsEmpty) return false;
        var you = game.Self;
        var scope = new LiveScope(source as Permanent, you, you.Game?.Services.Effects);
        foreach (var player in game.AllPlayers)
            foreach (var card in player.Zones.Battlefield.CardsView)
                if (card is Permanent permanent && LiveDefinition.Picks(selector, scope, permanent)
                    && CountersService.CanPut(new CounterAddIntent(permanent, instruction.Counter, instruction.Count) { ByEffect = true, PutBy = you }))
                    return true;

        return false;
    }
}
