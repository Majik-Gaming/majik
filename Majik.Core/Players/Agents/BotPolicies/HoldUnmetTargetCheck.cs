using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Targeting;

namespace Majik.Core.Players.Agents.BotPolicies;

/// <summary>Waits with "destroy" or "counter target ... if its mana value is 2 or less" while nothing of an opponent passes the
/// check. Everything is a legal target and the spell would do nothing (CR 115.1, 608.2c).</summary>
internal sealed class HoldUnmetTargetCheck() : CastHold(260, 260)
{
    internal override bool Holds(ref CastHoldQuestion cast) =>
        cast.Definition is { Modes.Count: 0, TargetRequests: [{ MinTargets: 1 } request], Effect: { } effect }
        && effect is EffectDef.Conditional { Condition: ConditionDef.TargetIs, Then: EffectDef.Destroy or EffectDef.CounterSpell }
            or EffectDef.Destroy { OnlyWithManaValue: not null }
        && FindsNothing(cast.Game, new TargetChooser(cast.Self, cast.Card, SourceIsSpell: true), request.Spec, effect);

    private static bool FindsNothing(GameContext game, TargetChooser chooser, TargetSpec spec, EffectDef effect)
    {
        var harm = effect is EffectDef.Conditional conditional ? conditional.Then : effect;
        return ConditionalTargetPolicy.Passing(game, effect, TargetEvaluator.Candidates(spec, game, chooser)) is { } passing
            && !passing.Any(candidate => JoinedTargetWorth.Score(harm, game, candidate) > 0);
    }
}
