using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Decisions;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Keywords;
using Majik.Core.Rules;
using Majik.Core.StateMachine;

namespace Majik.Core.Players.Agents.BotPolicies;

/// <summary>Value a card from a shown library prefix using the same mana forecast as outside-card picks.</summary>
internal static class TopSelection
{
    internal static ICard? Pick(Player self, IReadOnlyList<ICard> eligible) => eligible.Count switch
    {
        0 => null,
        1 => eligible[0],
        _ => OutsideCardPolicy.Best(self, eligible),
    };

    internal static ICard? PickTimedExile(Player self, IReadOnlyList<ICard> eligible, LibraryDistributionPick pick)
    {
        var from = pick.PlayableFromExile.Count == 0 ? eligible : pick.PlayableFromExile;
        return from.Count > 1 ? OutsideCardPolicy.Best(self, from, pick.PlayedNextTurn) : Pick(self, from);
    }

    /// <summary>Whether the window holds a main phase after the player's lands untap again (CR 502.3).</summary>
    internal static bool ReachesNextTurn(GameContext game, Player player, ExilePlayExpiry expiry) =>
        expiry == ExilePlayExpiry.EndOfYourNextTurn || expiry == ExilePlayExpiry.UntilYourNextEndStep
            && !(game.ActivePlayer == player && game.CurrentPhase is { } step && step < StepStateType.End);

    // Every card exiled unseen is a draw step less to win in (CR 504.1, 704.5b).
    private const int DrawsKept = 5;

    /// <summary>Whether exiling the top cards leaves a library to go on with. X is what the caster would announce, one at least.</summary>
    internal static bool KeepsLibrary(GameContext game, EffectDef? effect, int x = 1)
    {
        if (effect is EffectDef.Sequence sequence) return sequence.Steps.All(step => KeepsLibrary(game, step, x));
        if (effect is not EffectDef.ExileTopForPlay exile) return true;
        var left = game.Self.Zones.Library.Count - PairedDrawPolicy.CommittedTakes(game, game.Self);
        return left > 0 && (left - (exile.Count is QuantityDef.Fixed count ? count.Value : x) >= DrawsKept
            || game.Self.Replacements?.SavesFromEmptyLibrary(game.Self) == true);
    }

    internal static bool HasMainInWindow(GameContext game, Player player, ExilePlayExpiry expiry) =>
        expiry == ExilePlayExpiry.EndOfYourNextTurn
        || game.ActivePlayer == player && game.CurrentPhase is { } step && step < StepStateType.End
        || expiry == ExilePlayExpiry.UntilYourNextEndStep;

    // Before the look, only counts are public.
    internal static int Gain(GameContext game, EffectDef.LookAndTakeToHand look) =>
        game.Self.Zones.Library.Count > (look.Reveals ? look.Count : 1)
            ? CreatureSacrificeActivationPolicy.PointsPerCard : 0;

    internal static int Gain(GameContext game, EffectDef.ExileTopForPlay exile)
    {
        if (exile.Count is not QuantityDef.Fixed count
            || game.CurrentPhase is not null && !HasMainInWindow(game, game.Self, exile.Expiry)) return 0;
        var cards = Math.Min(exile.ChooseOne ? 1 : count.Value, game.Self.Zones.Library.Count);
        // Use only the public count. A top card with a deadline is worth less than a card in hand.
        // One that waits for the next turn's lands and land play is worth nearly a card in hand.
        return Math.Max(0, cards) * (exile.Expiry == ExilePlayExpiry.EndOfYourNextTurn
            ? CreatureSacrificeActivationPolicy.PointsPerCard - 1 : CreatureSacrificeActivationPolicy.PointsPerCard / 2);
    }

    internal static bool Allows(GameContext game, IActivatedAbility ability)
    {
        if (ability is ActivatedAbility { Definition: ActivatedAbilityDef { Effect: EffectDef.ExileTopForPlay exile } })
            return KeepsLibrary(game, exile) && HasMainInWindow(game, game.Self, exile.Expiry)
                && (TreasureExileActivationPolicy.Judges(ability) || (exile.Expiry == ExilePlayExpiry.EndOfYourNextTurn
                    ? IsTheMoment(game, ability) : TreasureExileActivationPolicy.CanUseThisTurn(ability, game)));
        if (ability is not ActivatedAbility
            {
                Definition: ActivatedAbilityDef { Effect: EffectDef.LookAndTakeToHand look } frame,
                Source: Permanent source,
            }) return true;
        if (Gain(game, look) == 0) return false;

        if (frame.Costs.Any(cost => cost is CostDef.SacrificeSelf)
            && CurrentCharacteristics.HasType(source, CardType.Land)
            && ObjectCostActivationPolicy.NeedsTheLand(source, game.Self)) return false;

        if (!ability.Costs.Any(cost => cost is ManaCostCost)
            || ActivationLegality.PreviewManaCost(ability, game.Self).CheapestTotal == 0) return true;

        return IsTheMoment(game, ability);
    }

    // CR 307.5, 513. What is used next turn at instant speed can wait until the end step before our untap.
    private static bool IsTheMoment(GameContext game, IActivatedAbility ability) => ability.IsSorcerySpeed
        ? ReferenceEquals(game.ActivePlayer, game.Self) && game.CurrentPhase is { } phase && phase.IsMain() && game.Stack.IsEmpty
        : game.CurrentPhase == StepStateType.End && CastJudge.NextTurnIsOurs(game);
}
