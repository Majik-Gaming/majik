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
            return canBlock && NeededAtHome(game) ? -blocking : menace - (game.CombatStillAhead && canAttack ? blocking / 2 : blocking);
        if (game.Self.Game?.AreOpponents(game.Self.Id, controller.Id) != true) return 0;
        return canBlock && OpensALethalAttack(game, controller) ? OpensTheLastAttack : blocking - menace;
    }

    // More than any one creature is worth as a blocker.
    private const int OpensTheLastAttack = 1000;

    // CR 701.60c: a suspected creature no longer stops the strongest attack an opponent has on the battlefield.
    private static bool NeededAtHome(GameContext game)
    {
        var blockers = Blockers(game.Self);
        return game.Opponents.Any(opponent => TakesTheLastLife(game.Self, blockers - 1, Powers(opponent, attacker =>
            BlockLegality.CanAttackAfterUntap(attacker, attacker.ActiveEffects, withHaste: true))));
    }

    private static bool OpensALethalAttack(GameContext game, Player defender)
    {
        if (!game.CombatStillAhead) return false;
        var blockers = Blockers(defender);
        var powers = Powers(game.Self, attacker => BlockLegality.CanAttack(attacker, out _, attacker.ActiveEffects));
        return !TakesTheLastLife(defender, blockers, powers) && TakesTheLastLife(defender, blockers - 1, powers);
    }

    // The blockers stop the strongest attackers, one each.
    private static bool TakesTheLastLife(Player defender, int blockers, int[] powers) =>
        OpponentThreat.TakesTheLastLife(defender, powers.Skip(blockers).Sum());

    private static int Blockers(Player player) => player.Zones.Battlefield.CardsView.OfType<Permanent>()
        .Count(card => card.IsEffectivelyCreature() && !card.IsTapped && !CombatAbilities.HasCantBlock(card));

    private static int[] Powers(Player player, Func<Permanent, bool> attacks) => [.. player.Zones.Battlefield.CardsView
        .OfType<Permanent>().Where(card => card.IsEffectivelyCreature() && attacks(card))
        .Select(card => Math.Max(0, card.CombatDamagePower())).OrderDescending()];
}
