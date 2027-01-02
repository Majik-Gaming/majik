using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Targeting;

namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed class TapOrUntapCast() : CastHold(330, 330)
{
    internal override bool Holds(ref CastHoldQuestion cast) => Worth(ref cast) is <= 0;

    internal static int? Worth(ref CastHoldQuestion cast)
    {
        var game = cast.Game;
        var card = cast.Card;
        if (cast.Definition is { Effect: { } effect } spell && TapOrUntapWorth.Affects(effect, 0))
        {
            if (effect is EffectDef.Sequence { Steps: [EffectDef.TapOrUntap, EffectDef.Draw { Count: QuantityDef.Fixed count }] })
            {
                if (count.Value > CastManaDrawPolicy.DrawsLeft(game, game.Self)) return 0;
                if (game.IsOwnMainPhase(game.Self)) return 1;
            }
            var best = 0;
            var chooser = new TargetChooser(game.Self, card, SourceIsSpell: true);
            foreach (var request in spell.TargetRequests)
                best = Math.Max(best, Best(game, request.Spec, chooser));
            return best;
        }
        return null;
    }

    internal static int Best(GameContext game, TargetSpec spec, TargetChooser chooser)
    {
        var best = 0;
        var pending = TapOrUntapWorth.PendingTargets(game);
        foreach (var candidate in TargetEvaluator.Candidates(spec, game, chooser))
            if (candidate is Permanent target && pending?.Contains(target) != true)
                best = Math.Max(best, TapOrUntapWorth.Value(game, target));
        return best;
    }
}
