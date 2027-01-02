using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Targeting;

namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed class HoldLosingReturn() : CastHold(360, 360)
{
    internal override bool Holds(ref CastHoldQuestion cast)
    {
        if (cast.Card is not Card { Definition.Faces: [var face] } card) return false;
        var aura = ReturnAuraTargets.Of(face);
        if (aura is null && face.Spell?.Effect is not EffectDef.ReturnToOwnersHand { ReturnsOneTarget: false }) return false;
        if (cast.Definition is not { } spell) return false;
        var game = cast.Game;
        var chooser = new TargetChooser(game.Self, cast.Card, SourceIsSpell: true);
        if (aura is not null && spell.TargetRequests is [var host])
            return BounceWorth.Pick(aura, game, TargetEvaluator.Candidates(host.Spec, game, chooser),
                host.MinTargets, host.MaxTargets, card as Permanent).Worth <= 0;
        if (spell.Effect is not EffectDef.ReturnToOwnersHand returned) return false;
        if (returned.Who is Affected.Each { ManaValue: null } group)
            return BounceWorth.Sweep(group, game) <= 0;
        if (returned.Who is Affected.TargetGroup && spell.TargetRequests is [var one, var two])
            return BounceWorth.Pair(game, TargetEvaluator.Candidates(one.Spec, game, chooser),
                TargetEvaluator.Candidates(two.Spec, game, chooser)).Worth <= 0;
        if (spell.TargetRequests is [var target] && (returned.YourHand || returned.WithAuras is not null
            || returned.Who is Affected.ControlledByTarget || target is { MaxTargets: > 1, ReadsAnnouncedX: false }))
            return BounceWorth.Pick(returned, game, TargetEvaluator.Candidates(target.Spec, game, chooser),
                target.MinTargets, target.MaxTargets, null).Worth <= 0;
        return false;
    }
}
