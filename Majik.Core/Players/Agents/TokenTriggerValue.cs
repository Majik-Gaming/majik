using Majik.Core.Abilities;
using Majik.Core.Definitions;
using Majik.Core.Simulation;

namespace Majik.Core.Players.Agents;

/// <summary>The value of a typed token batch from the firing's public facts.</summary>
public static class TokenTriggerValue
{
    public static double? Of(ITriggeredAbility trigger)
    {
        if (trigger is not TriggeredAbility firing) return null;
        var effect = firing.DefinedEffect ?? (firing.Program as TriggerProgram.ChapterProgram)?.Chapter.Effect;
        if (effect is not EffectDef.CreateCreatureTokens tokens) return null;
        if (tokens.OpponentMultiplier is not null || tokens.Count is QuantityDef.OpponentsAttackedThisTurn)
            return tokens.Count.For(firing.Controller);
        if (tokens is not { ExileAtNextEndStep: not null, Count: QuantityDef.Fixed count }) return null;

        var size = tokens.BodySize is QuantityDef.TriggeringCastManaSpent ? firing.TriggeringCastManaSpent ?? 0 : (int?)null;
        var toughness = size ?? tokens.Toughness;
        if (toughness <= 0) return 0;
        return count.Value * (1 + ((double)(size ?? tokens.Power) + toughness) / 2) * 0.5;
    }
}
