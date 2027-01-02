using Majik.Core.Abilities;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Simulation;
using Majik.Core.Rules;
using Majik.Core.Primitives;
using Majik.Core.Tokens;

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
                { Definition: { When: TriggerDef.DiesSelf or TriggerDef.LeavesSelf, If: null, Optional: false } frame }) continue;
            if (frame.When is TriggerDef.LeavesSelf
                && frame.Effect is not EffectDef.CreateCreatureTokens { Count: QuantityDef.SourcePower }) continue;

            // CR 603.10a, 608.2h: forecast the dying object's current characteristics and the visible graveyard.
            if (frame.Effect is EffectDef.CreateTokensTogether together)
            {
                var aboutToDie = ResolutionContext.For(you, agent: null, game: null, chosenTargets: null, source: source);
                points += MixedPoints(together, new EffectContext(aboutToDie, source), source);
                continue;
            }
            if (frame.Effect is not EffectDef.CreateCreatureTokens tokens || !CreatureTokenEffectFamily.IsDeathCount(tokens.Count))
                continue;
            var resolution = ResolutionContext.For(you, agent: null, game: null, chosenTargets: null, source: source);
            var count = tokens.Count.Evaluate(new EffectContext(resolution, source));
            if (tokens.Count is QuantityDef.InView && !source.IsToken && !source.IsFaceDown
                && source.Owner == you && CurrentCharacteristics.HasType(source, CardType.Creature))
                count++;
            if (count <= 0) continue;
            points += you.Replacements?.Has<TokenCreationIntent>() == true
                ? Points(Forecast(new(you, tokens.TokenSpec(), count), source))
                : count * ((double)tokens.Power + tokens.Toughness + tokens.Keywords.Count) * (tokens.CannotBlock ? 0.75 : 1);
        }
        // CR 400.7. Even with both persist and undying, at most one returns this card.
        return points + returnValue + (you.Game?.Services.Triggers is { HasWatchedDepartures: true } triggers
            ? triggers.WatchedDeparture(source, you).Points : 0);
    }

    // Forecast only the public, deterministic token replacements. Never spend a replacement's one opportunity.
    internal static TokenCreationIntent Forecast(TokenCreationIntent intent, Permanent? leaving)
    {
        if (intent.Controller.Replacements is not { } replacements || !replacements.Has<TokenCreationIntent>()) return intent;
        var applicable = replacements.Registered<TokenCreationIntent>()
            .Where(effect => effect is (TokenDoublerReplacement or ModifyTokenCreation
                or FaceReplacement<TokenCreationIntent> { Inner: ModifyTokenCreation })
                && effect is IReplacementSource { Source: Permanent { IsPresentOnBattlefield: true, IsFaceDown: false } source }
                && !ReferenceEquals(source, leaving) && !replacements.IsGatedByItsSource(effect))
            .OrderBy(static effect => effect is TokenDoublerReplacement or ModifyTokenCreation { IsMultiplier: true }
                or FaceReplacement<TokenCreationIntent> { Inner: ModifyTokenCreation { IsMultiplier: true } })
            .ToList();

        // Prefer additions before multipliers. A new kind of token can make an earlier effect apply (CR 616.1f).
        for (var index = 0; index < applicable.Count;)
        {
            var effect = applicable[index];
            if (!effect.Applies(intent, []))
            {
                index++;
                continue;
            }
            intent = effect.Preview(intent, []) ?? intent;
            applicable.RemoveAt(index);
            index = 0;
        }
        return intent;
    }

    internal static int ForecastCount(EffectDef.CreateCreatureTokens token, Permanent leaving, Player creator, int count)
    {
        if (count <= 0) return 0;
        if (creator.Replacements is not { } replacements || !replacements.Has<TokenCreationIntent>()) return count;
        var spec = token.TokenSpec();
        var adjusted = Forecast(new(creator, spec, count), leaving);
        var total = 0;
        for (var i = 0; i < adjusted.PartCount; i++)
        {
            var part = adjusted.PartAt(i);
            if (part.Spec == spec) total += part.Count;
        }
        return total;
    }

    internal static double CountedPoints(EffectDef.CreateCreatureTokens tokens, Player creator, int amount,
        Permanent? leaving = null)
    {
        if (amount <= 0) return 0;
        var points = Points(Forecast(new(creator, tokens.TokenSpec(), amount), leaving));
        return tokens.EntersTapped ? points * 0.75 : points;
    }

    private static double MixedPoints(EffectDef.CreateTokensTogether together, EffectContext context, Permanent? leaving)
    {
        TokenCreationIntent? proposed = null;
        Func<QuantityDef, int> evaluate = quantity => quantity.Evaluate(context);
        foreach (var effect in together.Parts)
        {
            if (effect.CreationPart(evaluate) is not { } part) continue;
            proposed = proposed is null ? new(context.Controller, part.Spec, part.Count)
                : proposed with { Additional = proposed.Additional.Add(part) };
        }
        return proposed is null ? 0 : Points(Forecast(proposed, leaving));
    }

    private static double Points(TokenCreationIntent intent)
    {
        var points = 0.0;
        for (var i = 0; i < intent.PartCount; i++)
        {
            var (spec, count, _) = intent.PartAt(i);
            points += count * (spec.IsCreature
                ? (spec.Power + (double)spec.Toughness + (spec.Keywords?.Count ?? 0))
                    * (spec.Keywords?.Contains(Combat.CombatAbilities.CantBlock) == true ? 0.75 : 1)
                : 1.0);
        }
        return points;
    }

    internal static int HitJoin(EffectDef.Instructions joined, Player controller, Permanent? source, int damage)
    {
        if (joined.Steps is [EffectDef.CreateCreatureTokens tokens, EffectDef.PutCounters put])
            return (int)CountedPoints(tokens, controller, damage) + (source is null ? 0
                : CreatureSacrificeActivationPolicy.CounterBonus * SelfAttackTokenValue.CountersOn(source, controller, put));
        var batch = (EffectDef.CreatePredefinedTokens)joined.Steps[1];
        var leaving = source is not null && SacrificeChoice.CanSacrifice(controller, source, default) ? source : null;
        return PredefinedTokensWorth.AfterReplacements(batch, controller, damage, givesUp: null, leaving)
            - (leaving is null ? 0 : SacrificeTradePolicy.CostOfGivingUp(leaving));
    }

    public static double? Of(ITriggeredAbility trigger)
    {
        if (trigger is not TriggeredAbility firing) return null;
        var effect = firing.DefinedEffect ?? (firing.Program as TriggerProgram.ChapterProgram)?.Chapter.Effect;
        if (effect is EffectDef.CreateTokensTogether together)
        {
            var source = firing.Source as ICard;
            var context = ResolutionContext.For(firing.Controller, agent: null, game: null, chosenTargets: null,
                source: source as Permanent, chosenX: firing.Firing.CastX, sourceCard: source) with
            {
                SourceObject = firing.SourceObject,
                TriggeringAmount = firing.TriggeringAmount,
                TriggeringCastManaSpent = firing.TriggeringCastManaSpent,
            };
            return MixedPoints(together, new EffectContext(context, source), leaving: null);
        }
        var permanent = firing.Source is Permanent { IsPresentOnBattlefield: true } live
            && live.Ref == firing.SourceObject ? live : null;
        if (effect is EffectDef.CreatePredefinedTokens { IsVariableTokenBatch: true } batch
            && ObservedCount(batch.Count) is { } predefined)
            return PredefinedTokensWorth.AfterReplacements(batch, firing.Controller, predefined, givesUp: null);
        if (effect is EffectDef.Instructions { Steps: [_, EffectDef.CreateCreatureTokens entry] }
            && JoinedRow.IsSacrificeAndEntryTokens(effect) && ObservedCount(entry.Count) is { } entryCount)
            return CountedPoints(entry, firing.Controller, entryCount, leaving: permanent?.Controller == firing.Controller ? permanent : null);
        if (effect is EffectDef.Instructions joined)
        {
            if (JoinedRow.IsCombatDamageTokenJoin(joined))
                return HitJoin(joined, firing.Controller, permanent, firing.TriggeringAmount ?? 0);
            if (JoinedRow.IsCounterCastThenTokens(joined) && joined.Steps[1] is EffectDef.CreateCreatureTokens fromCast)
            {
                var points = CountedPoints(fromCast, firing.Controller, firing.TriggeringCastManaSpent ?? 0);
                return firing.Firing.CastSpell is { } cast
                    && firing.Controller.Game?.Services.Stack.Contains(cast) == true
                    && CounterRules.CanBeCountered(cast)
                    ? points - CreatureSacrificeActivationPolicy.PointsPerCard : points;
            }
        }
        if (effect is not EffectDef.CreateCreatureTokens tokens) return null;
        if ((tokens.HasInstructionValue || CreatureTokenEffectFamily.IsCountedAttackingBatch(tokens))
            && ObservedCount(tokens.Count) is { } counted)
            return CountedPoints(tokens, firing.Controller, counted);
        if (tokens.OpponentMultiplier is not null || tokens.Count is QuantityDef.OpponentsAttackedThisTurn)
            return tokens.Count.For(firing.Controller);
        if (tokens.Count is QuantityDef.TriggeringEventAmount)
            return CountedPoints(tokens, firing.Controller, firing.TriggeringAmount ?? 0);
        if (tokens is not { Fate: not null, Count: QuantityDef.Fixed count }) return null;

        var size = tokens.BodySize is QuantityDef.TriggeringCastManaSpent ? firing.TriggeringCastManaSpent ?? 0 : (int?)null;
        var toughness = size ?? tokens.Toughness;
        if (toughness <= 0) return 0;
        return BriefTokenPolicy.FiringWorth(tokens, firing.Controller, count.Value, size ?? tokens.Power, toughness);

        int? ObservedCount(QuantityDef quantity) => AmountForecast.OnFiring(quantity, firing)
            ?? AmountForecast.For(quantity, firing.Controller, source: permanent);
    }
}
