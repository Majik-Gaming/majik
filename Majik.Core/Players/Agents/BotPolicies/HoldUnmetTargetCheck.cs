using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.Players.Agents.BotPolicies;

/// <summary>Waits with "destroy" or "counter target ... if its mana value is 2 or less" while nothing of an opponent passes the
/// check. Everything is a legal target and the spell would do nothing (CR 115.1, 608.2c).</summary>
internal sealed class HoldUnmetTargetCheck() : CastHold(260, 260)
{
    internal override bool Holds(ref CastHoldQuestion cast)
    {
        if (cast.Definition is not { Modes.Count: 0, TargetRequests: [{ MinTargets: 1 } request], Effect: { } effect })
            return false;
        var harm = effect is EffectDef.Conditional conditional ? conditional.Then : effect;
        if (harm is not (EffectDef.Destroy or EffectDef.CounterSpell)) return false;
        var game = cast.Game;
        var chooser = new TargetChooser(cast.Self, cast.Card, SourceIsSpell: true);
        return ConditionalTargetPolicy.Passing(game, effect, TargetEvaluator.Candidates(request.Spec, game, chooser)) is { } passing
            && !passing.Any(candidate => JoinedTargetWorth.Score(harm, game, candidate) > 0);
    }
}
