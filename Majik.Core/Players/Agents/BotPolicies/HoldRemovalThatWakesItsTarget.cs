using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.Players.Agents.BotPolicies;

/// <summary>A spell for a noncreature permanent waits when casting it turns every one it could take into a creature: the
/// trigger resolves first (CR 603.3), and the spell then has an illegal target (CR 608.2b).</summary>
internal sealed class HoldRemovalThatWakesItsTarget() : CastHold(92, 92)
{
    internal override bool Holds(ref CastHoldQuestion cast)
    {
        if (cast.Definition is not { TargetRequests: [{ MinTargets: 1 } request] }
            || !RefusesCreatures(request.Spec.Description)) return false;
        var seen = false;
        var chooser = new TargetChooser(cast.Self, cast.Card, SourceIsSpell: true);
        foreach (var candidate in TargetEvaluator.Candidates(request.Spec, cast.Game, chooser))
        {
            if (candidate is not Permanent { Controller: { } controller } permanent || controller == cast.Self) continue;
            if (!ContextOpponents.AreOpposed(cast.Self, controller) || !Wakes(permanent, cast.Card)) return false;
            seen = true;
        }
        return seen;
    }

    private static bool RefusesCreatures(string words) =>
        words.Contains("noncreature", StringComparison.Ordinal)
        || words.Contains("enchantment", StringComparison.Ordinal)
            && !words.Contains("creature", StringComparison.Ordinal)
            && !words.Contains("nonland permanent", StringComparison.Ordinal);

    private static bool Wakes(Permanent sleeper, ICard spell) =>
        !sleeper.IsEffectivelyCreature()
        && sleeper.Abilities.Any(ability => ability is TriggeredAbility { Definition:
            {
                When: TriggerDef.SpellCast
                {
                    Who: TriggerPlayer.AnOpponent or TriggerPlayer.APlayer, Spell: var kind, Nth: null, ManaValue: null,
                },
                Effect: EffectDef.BecomeForm { Type: CardType.Creature },
            } }
            && (kind is null || Triggers.CastMatches(spell, kind)));
}
