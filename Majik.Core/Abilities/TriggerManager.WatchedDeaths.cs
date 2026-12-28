using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Layers;
using Majik.Core.Zones;

namespace Majik.Core.Abilities;

public partial class TriggerManager
{
    private Dictionary<ObjectRef, List<RepeatingDelayedTriggeredAbility>>? _watchedDeaths;

    private void IndexWatchedDeaths(RepeatingDelayedTriggeredAbility watch)
    {
        var index = _watchedDeaths ??= [];
        foreach (var item in watch.About.Named)
        {
            if (!index.TryGetValue(item.Ref, out var listeners)) index.Add(item.Ref, listeners = []);
            listeners.Add(watch);
        }
    }

    private void RemoveWatchedDeaths(RepeatingDelayedTriggeredAbility watch)
    {
        var index = _watchedDeaths!;
        foreach (var item in watch.About.Named)
            if (index.TryGetValue(item.Ref, out var listeners) && listeners.Remove(watch) && listeners.Count == 0)
                index.Remove(item.Ref);
        if (index.Count == 0) _watchedDeaths = null;
    }

    // CR 603.7b, 603.10a, 700.4. Only this departing incarnation's watches are
    // candidates. Each event in a simultaneous move retains its own match.
    private void MatchWatchedDeaths(CardMovedEvent move)
    {
        if (_watchedDeaths is not { } index || move is not { LeavesBattlefield: true, ToZone: ZoneType.Graveyard }
            || move.ObjectThatLeft is not { } departed || !index.TryGetValue(departed, out var listeners)) return;

        foreach (var ability in listeners)
        {
            if (!ability.Controller.IsInGame) continue; // CR 800.4d
            var source = new TriggerSourceAtMove(ability.CreationSource.Object, ability.Controller, DurationHistory.Of(ability.Source));
            if (Match(ability, move, source) is { } match) (move.Matches ??= []).Add(match);
        }
    }
}
