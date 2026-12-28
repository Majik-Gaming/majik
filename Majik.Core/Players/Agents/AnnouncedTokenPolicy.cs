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
using Majik.Core.Tokens;
using Majik.Core.Zones;

namespace Majik.Core.Players.Agents;

/// <summary>Both bots value an announced-X batch by the tokens it creates. A spell or activation that only creates the
/// batch needs a positive X. A temporary protection rider can justify casting for zero (CR 107.3a, 611.2c).</summary>
public static class AnnouncedTokenPolicy
{
    public static bool MakesTokens(EffectDef? effect) => effect?.MakesAnnouncedTokens == true;

    internal static EffectDef.GrantKeywords? Protection(EffectDef? effect) =>
        effect is EffectDef.Sequence { MakesAnnouncedTokens: true } sequence
            ? sequence.Steps.OfType<EffectDef.GrantKeywords>().FirstOrDefault(grant =>
                grant.Who is Affected.Each && grant.Duration == DurationDef.UntilEndOfTurn
                && grant.Keywords.Any(keyword => keyword.Name is "Indestructible" or "Hexproof" or "Shroud"))
            : null;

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
        var protection = Protection(effect);
        if (protection is not null)
        {
            if (!TurnChangePolicy.HoldsSpell(definition with { Effect = protection }, card, game.Self, game)) return true;
            // Leave instant protection available until the last chance to make a new team before our turn.
            if (card.Zone != ZoneType.Exile && CurrentCharacteristics.HasType(card, CardType.Instant)
                && (game.CurrentPhase != StepStateType.End
                    || !ReferenceEquals(Majik.Core.Game.Game.NextInTurnOrder(game.AllPlayers, game.ActivePlayer), game.Self))) return false;
        }
        if (protection is null && HasValueWithoutTheBatch(effect, game)) return true;
        return (AimedByXPolicy.Applies(definition)
            ? AimedByXPolicy.ChooseX(game, card, definition, alternative, additional, fixedX)
            : ChooseX(game, card, definition, alternative, additional, fixedX)) is > 0;
    }

    // The rest of a sequence may still be worth casting for zero, if it can reach something already present.
    private static bool HasValueWithoutTheBatch(EffectDef effect, GameContext game) => effect switch
    {
        { OnlyMakesAnnouncedTokens: true } => false,
        EffectDef.Sequence sequence => sequence.Steps.Any(step => HasValueWithoutTheBatch(step, game)),
        EffectDef.PutCounters { Who: Affected.Each group } => game.Self.Zones.Battlefield.CardsView
            .OfType<Permanent>().Any(card => group.Includes(card, game.Self)),
        _ => true,
    };

    public static bool WorthActivating(GameContext game, IActivatedAbility ability)
    {
        if (ability is not ActivatedAbility activation || ChooseActivationX(game, activation) is not { } x) return true;
        if (x == 0) return false;
        // A land that makes mana each turn is worth more than one payment.
        return x > 1 || activation.Definition is not ActivatedAbilityDef
            { Effect: EffectDef.CreatePredefinedTokens { Token: var token } } frame || token != PredefinedToken.Treasure
            || !frame.Costs.OfType<CostDef.SacrificeSelf>().Any()
            || activation.Source is not ICard land || !CurrentCharacteristics.HasType(land, CardType.Land)
            || !land.Abilities.OfType<IManaAbility>().Any();
    }

    public static int? ChooseActivationX(GameContext game, ActivatedAbility ability)
    {
        if (ability.Definition is not ActivatedAbilityDef frame || !frame.Effect.OnlyMakesAnnouncedTokens) return null;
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
