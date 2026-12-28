using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed class HoldUnneededRegeneration() : CastHold(85, 85)
{
    internal override bool Holds(ref CastHoldQuestion cast)
    {
        if (cast.Definition is not { Effect: EffectDef.Regenerate regeneration } spell) return false;
        var game = cast.Game;
        return regeneration.Who switch
        {
            Affected.Target when spell.TargetRequests is [var target] => !TargetEvaluator
                .Candidates(target.Spec, game, new TargetChooser(cast.Self, cast.Card))
                .OfType<Permanent>().Any(p => RegenerationWorth.For(game, p) > 0),
            Affected.Each each => RegenerationWorth.ForGroup(game, each, givesUp: null) == 0,
            _ => false,
        };
    }
}
