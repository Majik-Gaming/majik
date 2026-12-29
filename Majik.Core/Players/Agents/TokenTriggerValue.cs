using Majik.Core.Abilities;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Simulation;

namespace Majik.Core.Players.Agents;

/// <summary>The value of a typed token batch, and of a group a death removes, from the firing's public facts.</summary>
public static class TokenTriggerValue
{
    /// <summary>Board points the visible self-death triggers give back if this permanent dies now: below zero when its death
    /// removes a group worth more to its controller than to the others (<see cref="GroupRemovalPolicy.DeathPoints"/>).</summary>
    public static double DeathBatchPoints(Permanent source)
    {
        if (source.Controller is not { } you || !source.IsPresentOnBattlefield) return 0;
        var abilities = source.EffectiveAbilities;
        var points = 0.0;
        var returnValue = 0.0;
        for (var index = 0; index < abilities.Count; index++)
        {
            if (abilities[index] is TriggeredAbility { KeywordName: ReturnOnDeath.PersistKeyword or UndyingFactory.Keyword } returns)
                returnValue = Math.Max(returnValue, ReturningCreaturePolicy.KeptPoints(source, returns.KeywordName));
            if (abilities[index] is TriggeredAbility { Definition: { When: TriggerDef.DiesSelf } death })
                points += GroupRemovalPolicy.DeathPoints(death, source, you);
            if (abilities[index] is not TriggeredAbility
                {
                    Definition: { When: TriggerDef.DiesSelf, If: null, Optional: false, Effect: EffectDef.CreateCreatureTokens tokens },
                } || !CreatureTokenEffectFamily.IsDeathCount(tokens.Count)) continue;

            // CR 603.10a, 608.2h: forecast the dying object's current characteristics and the visible graveyard.
            var resolution = ResolutionContext.For(you, agent: null, game: null, chosenTargets: null, source: source);
            var count = tokens.Count.Evaluate(new EffectContext(resolution, source));
            if (tokens.Count is QuantityDef.InView && !source.IsToken && !source.IsFaceDown
                && source.Owner == you && CurrentCharacteristics.HasType(source, CardType.Creature))
                count++;
            points += ForecastCount(tokens, source, you, count) * ((double)tokens.Power + tokens.Toughness + tokens.Keywords.Count)
                * (tokens.CannotBlock ? 0.75 : 1);
        }
        // CR 400.7. Even with both persist and undying, at most one returns this card.
        return points + returnValue;
    }

    // A public doubler can be forecast without applying a replacement or asking for a choice (CR 614.16).
    internal static int ForecastCount(EffectDef.CreateCreatureTokens token, Permanent leaving, Player creator, int count)
    {
        if (count <= 0) return 0;
        if (creator.Replacements is not { } replacements || !replacements.Has<TokenCreationIntent>()) return count;
        var intent = new TokenCreationIntent(creator, token.TokenSpec(), count);
        foreach (var effect in replacements.Registered<TokenCreationIntent>())
            if (effect is TokenDoublerReplacement { Source: Permanent { IsPresentOnBattlefield: true, IsFaceDown: false } source }
                && !ReferenceEquals(source, leaving) && !replacements.IsGatedByItsSource(effect)
                && effect.Applies(intent, []))
                count = (int)Math.Min(2L * count, int.MaxValue);
        return count;
    }

    public static double? Of(ITriggeredAbility trigger)
    {
        if (trigger is not TriggeredAbility firing) return null;
        var effect = firing.DefinedEffect ?? (firing.Program as TriggerProgram.ChapterProgram)?.Chapter.Effect;
        if (effect is not EffectDef.CreateCreatureTokens tokens) return null;
        if (tokens.OpponentMultiplier is not null || tokens.Count is QuantityDef.OpponentsAttackedThisTurn)
            return tokens.Count.For(firing.Controller);
        if (tokens is not { Fate: not null, Count: QuantityDef.Fixed count }) return null;

        var size = tokens.BodySize is QuantityDef.TriggeringCastManaSpent ? firing.TriggeringCastManaSpent ?? 0 : (int?)null;
        var toughness = size ?? tokens.Toughness;
        if (toughness <= 0) return 0;
        return BriefTokenPolicy.FiringWorth(tokens, firing.Controller, count.Value, size ?? tokens.Power, toughness);
    }
}
