using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Players.Agents;

public static partial class SpellCopyPolicy
{
    private static TargetRequest? RemovalRequest(Spell spell) =>
        spell.Card is Card { PrintedDefinition.Faces: [{ Spell.Effect: EffectDef.DestroyThenExileUntilNonland { Who.Slot: 0 } }] }
        && spell.RetargetRequests is [{ Spec: { Filter: ZoneSelector { Zone: ZoneType.Battlefield }, Min: 1, Max: 1 } } request]
            ? request : null;

    // CR 702.144a and 707.10c. The opposing copy goes first. Give it to the opponent least able
    // to hurt this seat. Count the original's destruction only once, even if a copy keeps its target.
    private static Player? RemovalRecipient(GameContext game, Spell spell, TargetRequest request, IEnumerable<Player> opponents,
        out int risk)
    {
        Player? recipient = null;
        var least = (Risk: int.MaxValue, Gain: int.MaxValue);
        foreach (var opponent in opponents)
        {
            var loss = 0;
            var gain = 0;
            foreach (var candidate in RemovalTargets(game, spell, request, opponent))
            {
                var value = RemovalValue(candidate, opponent);
                gain = Math.Max(gain, value);
                if (candidate is Permanent permanent && ReferenceEquals(permanent.Controller, game.Self))
                    loss = Math.Max(loss, value);
            }
            if (recipient is not null && (loss, gain).CompareTo(least) >= 0) continue;
            recipient = opponent;
            least = (loss, gain);
        }
        risk = least.Risk;
        return recipient;
    }

    private static IReadOnlyList<object> RemovalTargets(GameContext game, Spell spell, TargetRequest request, Player controller) =>
        TargetEvaluator.Candidates(request.Spec, game, RemovalChooser(spell, controller));

    private static TargetChooser RemovalChooser(Spell spell, Player controller) =>
        new(controller, spell.Card, SourceIsSpell: true, X: spell.ChosenX)
        {
            Self = NotYetMade,
            SourceObject = spell.SourceObject,
        };

    private static HeldTarget? ReservedRemoval(GameContext game, Spell spell, TargetRequest request)
    {
        if (!ReferenceEquals(spell.Controller, game.Self) || !game.Stack.Contains(spell)
            || spell.HeldTargetsForChange().Slots is not [[var original]]) return null;
        return TargetEvaluator.StillLegal(request.Spec, original, game, RemovalChooser(spell, game.Self))
            ? original : null;
    }

    private static (Permanent? Target, int Gain) BestRemoval(IEnumerable<object> targets, Player controller, HeldTarget? reserved)
    {
        Permanent? best = null;
        var gain = 0;
        foreach (var candidate in targets)
        {
            if (candidate is not Permanent permanent || reserved is { } taken && taken.Names(permanent)) continue;
            var value = RemovalValue(permanent, controller);
            if (value <= gain) continue;
            best = permanent;
            gain = value;
        }
        return (best, gain);
    }

    private static int RemovalValue(object target, Player controller) =>
        target is Permanent permanent && permanent.Controller is { } defender && !ReferenceEquals(controller, defender)
            && controller.Game?.AreOpponents(controller.Id, defender.Id) != false
            && !ShieldCounter.SurvivesDestroy(permanent) && permanent.RegenerationShieldCount == 0
            ? RequiredTargetsPolicy.RemovalValue(permanent, offersFreeSpell: true)
            : 0;
}
