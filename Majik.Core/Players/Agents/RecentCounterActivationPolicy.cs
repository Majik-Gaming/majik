using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Services;
using Majik.Core.Targeting;

namespace Majik.Core.Players.Agents;

/// <summary>The bots' one rule for an activation that puts +1/+1 counters on what entered this turn (CR 122.1, 400.7): only
/// for a creature of the bot's own that can get them, and for a group only when more of its own than of the others' would.
/// Read from the public battlefield.</summary>
internal static class RecentCounterActivationPolicy
{
    internal static bool WorthActivating(IActivatedAbility ability, GameContext game)
    {
        if (ability is not ActivatedAbility { Definition: ActivatedAbilityDef frame } activation
            || CountersOf(frame.Effect) is not { Count: > 0 } put || put.Counter != CounterType.PlusOnePlusOne
            || !ReadsEntries(put.Who, frame)) return true;
        if (!game.Stack.IsEmpty) return false;

        var (own, others) = (0, 0);
        foreach (var permanent in put.Who.Foreseen(activation, game))
        {
            if (!CountersService.CanPut(new CounterAddIntent(permanent, put.Counter, put.Count) { ByEffect = true, PutBy = game.Self }))
                continue;
            if (permanent.Controller == game.Self) own++;
            else others++;
        }
        return put.Who is Affected.Each ? own > others : own > 0;
    }

    private static EffectDef.PutCounters? CountersOf(EffectDef effect) => effect switch
    {
        EffectDef.PutCounters put => put,
        EffectDef.Sequence { Steps: [EffectDef.PutCounters put, EffectDef.Conditional { Condition: ConditionDef.CountersPutThisWay count }] }
            when count.Follows(put) => put,
        _ => null,
    };

    private static bool ReadsEntries(Affected who, ActivatedAbilityDef frame) => who switch
    {
        Affected.Each { Filter: ZoneSelector { Filter.ReadsEntryHistory: true } } => true,
        Affected.Target { Slot: 0 } => frame.Targets is [{ Filter: ZoneSelector { Filter.ReadsEntryHistory: true } }],
        _ => false,
    };
}
