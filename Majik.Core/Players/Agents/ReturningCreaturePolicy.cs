using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Keywords;
using Majik.Core.Zones;

namespace Majik.Core.Players.Agents;

/// <summary>Public combat value kept when a creature dies and returns to its controller.</summary>
internal static class ReturningCreaturePolicy
{
    internal static double KeptPoints(Permanent creature, string? keyword)
    {
        // CR 702.79a, 702.93a, 111.8. It returns to its owner with a fresh counter.
        if (creature.IsToken || creature.IsFaceDown || creature.Controller != creature.Owner
            || creature.PrintedPowerToughness is not { } body)
            return 0;

        var counter = keyword switch
        {
            ReturnOnDeath.PersistKeyword when creature.Counters.Count(CounterType.MinusOneMinusOne) == 0 => -1,
            UndyingFactory.Keyword when creature.Counters.Count(CounterType.PlusOnePlusOne) == 0 => 1,
            _ => 0,
        };
        if (counter == 0 || body.Toughness + counter <= 0 || IsExiledInstead(creature)) return 0;

        // Keep the returning body's size and two points for still having the card in play.
        return Math.Max(0.0, (double)body.Power + counter) + body.Toughness + counter + 2;
    }

    // CR 614.6, 700.4. A creature that a public effect would exile instead of putting it into a graveyard does not die.
    internal static bool IsExiledInstead(Permanent creature)
    {
        if (creature.Owner?.Replacements is not { } replacements || !replacements.Has<ZoneMoveIntent>()) return false;
        var death = new ZoneMoveIntent(creature, ZoneType.Battlefield, ZoneType.Graveyard);
        // A definition card's replacement is registered inside its face's wrapper, which says whether that face is up.
        foreach (var effect in replacements.Registered<ZoneMoveIntent>())
            if ((effect is Definitions.FaceReplacement<ZoneMoveIntent> face ? face.Inner : effect)
                    is GraveyardExileReplacement or Keywords.UnearthExileReplacement
                && effect.Applies(death, [])) return true;
        return false;
    }
}
