using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Game.Activating;
using Majik.Core.Layers;
using Majik.Core.Payments;
using Majik.Core.StateMachine;
using Majik.Core.Zones;

namespace Majik.Core.Players.Agents;

/// <summary>Both bots value an announced-X batch by the tokens it creates. A spell or activation that only creates the
/// batch needs a positive X. A temporary protection rider can justify casting for zero (CR 107.3a, 611.2c).</summary>
public static class AnnouncedTokenPolicy
{
    private static bool CreatesBatch(EffectDef? effect) => effect is
        EffectDef.CreateCreatureTokens { Count: QuantityDef.X } or EffectDef.CreatePredefinedTokens { Count: QuantityDef.X };

    public static bool MakesTokens(EffectDef? effect)
    {
        if (CreatesBatch(effect)) return true;
        if (effect is EffectDef.Sequence sequence)
            for (var i = 0; i < sequence.Steps.Count; i++)
                if (MakesTokens(sequence.Steps[i])) return true;
        if (effect is EffectDef.Modal modal)
            for (var i = 0; i < modal.Modes.Count; i++)
                if (MakesTokens(modal.Modes[i].Effect)) return true;
        return false;
    }

    private static bool OnlyTokens(EffectDef effect) => effect switch
    {
        EffectDef.Sequence sequence => sequence.Steps.All(OnlyTokens),
        _ => CreatesBatch(effect),
    };

    internal static double ModeWorth(EffectDef effect, ModeJudge.View view, int x) => effect switch
    {
        EffectDef.Sequence sequence => sequence.Steps.Sum(step => ModeWorth(step, view, x)),
        _ => CreatesBatch(effect) ? x : effect.ModeWorth(view),
    };

    public static int? ChooseX(GameContext game, ICard card, SpellDefinition definition,
        IAlternativeCost? alternative = null, IReadOnlyList<IAdditionalCost>? additional = null, int? fixedX = null)
    {
        if (!MakesTokens(definition.Effect) && !MakesTokens(definition.Kicked?.Effect)) return null;
        var cast = game.Stack.FindCast(card);
        if (cast?.Definition is { } announced && definition.Modes.Count == announced.Modes.Count)
            definition = announced;
        if (!MakesTokens(definition.Effect)) return null;
        if (cast?.Definition?.Effect is EffectDef.Modal modal && cast.Modes is { Count: > 0 } modes
            && !modes.Any(mode => modal.Modes[mode].Effect.ReadsAnnouncedX)) return 0;
        return AimedByXPolicy.FindX(game, card, definition, alternative, additional, fixedX, static _ => true) ?? 0;
    }

    public static bool WorthCasting(GameContext game, ICard card, SpellDefinition definition,
        IAlternativeCost? alternative = null, IReadOnlyList<IAdditionalCost>? additional = null, int? fixedX = null)
    {
        if (!definition.HasVariableX || definition.Effect is not { } effect || effect is EffectDef.Modal
            || !MakesTokens(effect)) return true;
        var protection = definition.Effect is EffectDef.Sequence steps
            ? steps.Steps.OfType<EffectDef.GrantKeywords>().FirstOrDefault(grant =>
                grant.Who is Affected.Each && grant.Duration == DurationDef.UntilEndOfTurn
                && grant.Keywords.Any(keyword => keyword.Name is "Indestructible" or "Hexproof" or "Shroud"))
            : null;
        if (protection is not null)
        {
            if (!TurnChangePolicy.HoldsSpell(definition with { Effect = protection }, card, game.Self, game)) return true;
            // Leave instant protection available until the last chance to make a new team before our turn.
            if (card.Zone != ZoneType.Exile && CurrentCharacteristics.HasType(card, CardType.Instant)
                && (game.CurrentPhase != StepStateType.End
                    || !ReferenceEquals(Majik.Core.Game.Game.NextInTurnOrder(game.AllPlayers, game.ActivePlayer), game.Self))) return false;
        }
        if (protection is null && !OnlyTokens(effect)) return true;
        return (AimedByXPolicy.Applies(definition)
            ? AimedByXPolicy.ChooseX(game, card, definition, alternative, additional, fixedX)
            : ChooseX(game, card, definition, alternative, additional, fixedX)) is > 0;
    }

    public static bool WorthActivating(GameContext game, IActivatedAbility ability) =>
        ability is not ActivatedAbility activation || ChooseActivationX(game, activation) is not 0;

    public static int? ChooseActivationX(GameContext game, ActivatedAbility ability)
    {
        if (ability.Definition is not ActivatedAbilityDef frame || !MakesTokens(frame.Effect) || !OnlyTokens(frame.Effect)) return null;
        var self = game.Self;
        var largest = game.SuggestedActivationX ?? ActivationTargetPreview.LargestX(ability, game, self.Game?.Services.Effects) ?? 0;
        if (largest == 0 || self.Zones.Hand.Count == 0) return largest;

        var activation = Activatable.Of(ability);
        var payer = PaymentContext.For(self);
        var spent = TotalCost.SourceSpentBy(activation.Costs, activation.Source as ICard);
        var floor = Price(0);
        if (floor.Spend.HasReservations) return largest;
        var reserve = CastJudge.ManaForFollowUp(game, null, floor.Match, payer, excludeVariableMana: true, spentSource: spent);
        if (reserve is null) return largest;
        for (var x = largest; x > 0; x--)
            if (CastJudge.CanFundBoth(payer.Search, self, Price(x).Match, reserve, spent)) return x;
        return 0;

        TotalCost Price(int x) => ActivationTotal.Of(activation, VariableXCostExpansion.Expand(activation.Costs, x), self, []);
    }
}
