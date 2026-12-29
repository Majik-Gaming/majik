using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Payments;
using Majik.Core.StateMachine;

namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed class PlaySpellDiscountFirst() : CastSetup(20, 20)
{
    internal override bool Prefers(GameContext game, CastSetupBid first, CastSetupBid next)
    {
        if (ReferenceEquals(first.Card, next.Card) || game.ActivePlayer != game.Self || !game.Stack.IsEmpty
            || game.CurrentPhase is not (StepStateType.PreCombatMain or StepStateType.PostCombatMain)
            || first.Card is not Permanent source || first.Alternative is not null
            || !StaticSpellPrice.Has(source, CostOperation.Reduce)) return false;
        var before = next.CostIn(game);
        var after = StaticSpellPrice.Forecast(game, game.Self, next.Card, next.Alternative, source);
        return after.CheapestTotal < before.CheapestTotal
            && CastJudge.CanFundBoth(PaymentContext.For(game.Self).Search, game.Self, first.CostIn(game), after);
    }
}
