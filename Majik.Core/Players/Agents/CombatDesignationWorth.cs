using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Game;

namespace Majik.Core.Players.Agents;

internal static class CombatDesignationWorth
{
    internal static int Goad(GameContext game, Permanent creature) => GoadTargetPolicy.Value(game, game.Self, creature);

    internal static int Suspect(GameContext game, Permanent creature)
    {
        if (creature.IsSuspected || creature.Controller is not { } controller) return 0;
        var power = Math.Max(0, creature.CombatDamagePower());
        var canBlock = !creature.IsTapped && !CombatAbilities.HasCantBlock(creature);
        var canAttack = !CombatDeclarationRules.ForbiddenToAttack(creature, creature.ActiveEffects);
        var menace = !CombatAbilities.HasMenace(creature) && canAttack ? power : 0;
        var blocking = canBlock ? 2 + Math.Max(0, creature.GetEffectiveToughness()) : 0;
        if (controller == game.Self)
            return menace - (game.CombatStillAhead && canAttack ? blocking / 2 : blocking);
        return game.Self.Game?.AreOpponents(game.Self.Id, controller.Id) == true ? blocking - menace : 0;
    }
}
