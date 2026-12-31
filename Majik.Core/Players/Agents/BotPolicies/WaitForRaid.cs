using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.StateMachine;
using Majik.Core.Zones;

namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed class WaitForRaid() : CastHold(21, 11)
{
    internal override bool Holds(ref CastHoldQuestion cast)
    {
        var game = cast.Game;
        var self = cast.Self;
        if (game.CurrentPhase != StepStateType.PreCombatMain || game.ActivePlayer != self || !game.CombatStillAhead
            || cast.Alternative is not null || cast.Card.Zone != ZoneType.Hand
            || game.TurnState?.CreaturesDeclaredAsAttackersBy(self) > 0
            || cast.Card is not Permanent { Definition: { } definition } permanent)
            return false;

        // CR 603.4, 508.6: a creature can use its conditional entry trigger after an attack this turn.
        var face = definition.AnnouncedFace(permanent) ?? definition.Faces[0];
        for (var index = 0; index < face.Abilities.Count; index++)
        {
            if (face.Abilities[index] is TriggeredAbilityDef
            {
                When: TriggerDef.EntersSelf,
                If: ConditionDef.YouAttackedWithAtLeast { Creatures: 1 } or ConditionDef.CountAtLeast
                {
                    Count: QuantityDef.TurnCount { Fact: QuantityDef.TurnFact.YourAttackers }, Minimum: 1,
                },
            })
                return CanAttackAnOpponent(game, self);
        }
        return false;
    }

    private static bool CanAttackAnOpponent(GameContext game, Player self)
    {
        var state = self.Game;
        var opponents = game.AllPlayers.Where(player => player != self && player.IsInGame
            && state?.AreOpponents(self.Id, player.Id) != false).ToArray();
        var effects = state?.Services.Effects;
        return self.Zones.Battlefield.CardsView.OfType<Permanent>().Any(creature =>
            CombatDeclarationRules.AttackerReason(creature, self, effects) is null
            && CombatDeclarationRules.DefendersFor(creature, opponents, effects).Count > 0);
    }
}
