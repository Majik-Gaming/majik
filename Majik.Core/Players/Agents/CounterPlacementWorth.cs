using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Services;

namespace Majik.Core.Players.Agents;

/// <summary>Whether placing +1/+1 counters is possible and who it helps, for an optional instruction (CR 603.5, 608.2d).</summary>
internal static class CounterPlacementWorth
{
    internal static OptionalTriggerPrompt? Offer(EffectDef.PutCounters placement, ResolutionContext resolution,
        ICard? source, OptionalTriggerPrompt offered)
    {
        var player = resolution.Controller;
        if (placement.Who is Affected.ThisObject)
        {
            if (source is not Permanent permanent || !resolution.SourceIsStillThatPermanent(permanent)
                || !CanPut(permanent, player, placement)) return null;
            return WithIntent(offered, Side(permanent, player));
        }

        var worth = 0;
        var possible = false;
        foreach (var recipient in placement.Who.Resolve(new EffectContext(resolution, source)))
        {
            if (recipient is not Permanent permanent || !CanPut(permanent, player, placement)) continue;
            possible = true;
            worth += ValueOfPlacement(permanent, player, placement.Count);
        }

        return possible ? WithIntent(offered, worth) : null;
    }

    private static OptionalTriggerPrompt WithIntent(OptionalTriggerPrompt offered, int worth) =>
        worth > 0 ? offered : offered with { Intent = BotIntent.BenefitsOpponent };

    private static int ValueOfPlacement(Permanent permanent, Player player, int count)
    {
        var body = permanent.IsEffectivelyCreature() ? 2 + Math.Clamp(permanent.GetEffectivePower(), 0, 10) : 1;
        return Side(permanent, player) * count * body;
    }

    internal static int Project(Permanent permanent, Player player, EffectDef.PutCounters placement)
    {
        if (!CanPut(permanent, player, placement)) return 0;
        if (placement.Counter != CounterType.MinusOneMinusOne)
            return ValueOfPlacement(permanent, player, placement.Count);

        // CR 704.5f–g. A shrink that kills buys the opposing creature's full value. A bot with an optional target
        // can keep the counter off its own creature and let the rest of the instruction resolve.
        if (SacrificeSituation.IsDoomed(permanent)) return 0;
        if (SacrificeGain.ShrinksToDeath(permanent, placement.Count))
            return -Side(permanent, player) * SacrificeTradePolicy.Value(permanent);
        return Side(permanent, player) > 0 ? -ValueOfPlacement(permanent, player, placement.Count) : 0;
    }

    private static int Side(Permanent permanent, Player player) =>
        permanent.Controller is { } current && current.Id != player.Id
            && player.Game?.AreOpponents(player.Id, current.Id) != false ? -1 : 1;

    private static bool CanPut(Permanent permanent, Player player, EffectDef.PutCounters placement) =>
        CountersService.CanPut(new CounterAddIntent(permanent, placement.Counter, placement.Count)
            { PutBy = player, ByEffect = true });
}
