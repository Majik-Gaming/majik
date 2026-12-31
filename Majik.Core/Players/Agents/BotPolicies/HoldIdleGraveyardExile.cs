using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Targeting;

namespace Majik.Core.Players.Agents.BotPolicies;

/// <summary>Waits with a spell that only exiles cards from graveyards (Shred Memory, Morningtide) until an opponent has more
/// there to lose than the caster: what <see cref="GraveyardHateActivationPolicy"/> asks of an activation, valued as a mode of a
/// modal spell is.</summary>
internal sealed class HoldIdleGraveyardExile() : CastHold(87, 87)
{
    internal override bool Holds(ref CastHoldQuestion cast) =>
        cast.Definition is { Effect: EffectDef.ExileFromGraveyards { Then: null } exile } spell
        && GainsNothing(cast.Game, cast.Card, spell, exile);

    private static bool GainsNothing(GameContext game, ICard card, SpellDefinition spell, EffectDef.ExileFromGraveyards exile)
    {
        var specs = new Seq<TargetSpec>(spell.TargetRequests.Select(request => request.Spec));
        var chooser = new TargetChooser(game.Self, card, SourceIsSpell: true);
        var pools = specs.Select(spec => (IReadOnlyList<object>)[.. TargetEvaluator.Candidates(spec, game, chooser)]).ToList();
        return exile.ModeWorth(new ModeJudge.View(game, game.Self, specs, pools, trackRemoved: false)) <= 0;
    }
}
