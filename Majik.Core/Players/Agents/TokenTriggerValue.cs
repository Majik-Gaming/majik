using Majik.Core.Abilities;
using Majik.Core.Definitions;

namespace Majik.Core.Players.Agents;

/// <summary>The tempo value of a token batch that lasts until the next end step, from the firing's public facts.</summary>
public static class TokenTriggerValue
{
    public static double? Of(ITriggeredAbility trigger)
    {
        if (trigger is not TriggeredAbility
            {
                DefinedEffect: EffectDef.CreateCreatureTokens
                {
                    ExileAtNextEndStep: not null, Count: QuantityDef.Fixed count,
                } tokens,
            } firing) return null;

        var size = tokens.BodySize is QuantityDef.TriggeringCastManaSpent ? firing.TriggeringCastManaSpent ?? 0 : (int?)null;
        var toughness = size ?? tokens.Toughness;
        if (toughness <= 0) return 0;
        return count.Value * (1 + ((double)(size ?? tokens.Power) + toughness) / 2) * 0.5;
    }
}
