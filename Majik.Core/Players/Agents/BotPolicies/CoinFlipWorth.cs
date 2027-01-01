using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Rules;

namespace Majik.Core.Players.Agents.BotPolicies;

/// <summary>A fair call does not change the two branch probabilities. Read the public position for each branch.</summary>
internal static class CoinFlipWorth
{
    internal const int LostGame = -1000;
    private const int CardValue = CreatureSacrificeActivationPolicy.PointsPerCard;

    internal static int Expected(EffectDef.FlipCoins flip, GameContext game, ICard source, int lifePrice = 0)
    {
        var probe = new LibraryTakeProbe(game.Self, source, 0, game, [], DrawsOnly: true);
        var combined = 0;
        foreach (var clause in flip.Clauses)
            combined += Arm(clause.Effect, game, source, probe, lifePrice);
        return combined;
    }

    private static int Arm(EffectDef effect, GameContext game, ICard source, LibraryTakeProbe probe, int lifePrice)
    {
        var you = game.Self;
        var draws = effect.CardsTakenFromLibrary(probe, you);
        var change = effect.LifeChange(probe, you);
        if (draws > CastManaDrawPolicy.DrawsLeft(game, you) && draws > 0
            || change < 0 && LifePayment.IsLethal(you, lifePrice - change))
            return LostGame;

        // A card for each player is worth nothing to one of them.
        var theirs = 0;
        foreach (var opponent in game.Opponents)
            if (opponent.IsInGame) theirs = Math.Max(theirs, effect.CardsTakenFromLibrary(probe, opponent));
        return (draws - theirs) * CardValue + change + Position(effect, game, source);
    }

    private static int Position(EffectDef effect, GameContext game, ICard source) =>
        effect is EffectDef.Instructions joined
            ? joined.Steps.Sum(step => Position(step, game, source))
            : effect.CoinFlipPositionValue(game, source);
}

internal sealed class HoldUnsafeCoinFlipSpell() : CastHold(170, 170)
{
    internal override bool Holds(ref CastHoldQuestion cast) =>
        cast.Definition?.Effect is EffectDef.FlipCoins { Flipper: Drawers.You } flip
        && CoinFlipWorth.Expected(flip, cast.Game, cast.Card) is var worth
        // An untargeted flip that gains nothing would only spend the card.
        && (flip.HasInstructionValue ? worth <= 0 : worth < 0);
}

internal sealed class CheckCoinFlipActivation() : ActivationCheck(191, 191)
{
    internal override bool Allows(GameContext game, Player self, IActivatedAbility ability)
    {
        if (ability is not ActivatedAbility { Definition: ActivatedAbilityDef { Effect: EffectDef.FlipCoins { Flipper: Drawers.You } flip } frame,
                Source: ICard source })
            return true;

        var life = ability.Costs.OfType<PayLifeCost>().Sum(cost => cost.Amount);
        if (life > 0 && LifePayment.IsLethal(self, life)) return false;
        // A named target is valued by the target policy. Untargeted flips have to be worth their price now.
        var expected = CoinFlipWorth.Expected(flip, game, source, life);
        return expected > 2 * life || frame.Targets.Count > 0 && expected > CoinFlipWorth.LostGame;
    }
}
