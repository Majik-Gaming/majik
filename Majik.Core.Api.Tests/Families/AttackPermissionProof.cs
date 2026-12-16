using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

internal static class AttackPermissionProof
{
    internal static ActivatedAbility Ability(Permanent wall) => wall.Abilities.OfType<ActivatedAbility>().Single();

    internal static AttackRequest Request(TestGame game, Player controller)
    {
        var effects = game.Services.Effects;
        return new AttackRequest(controller, CombatDeclarationRules.EligibleAttackers(controller, game.Players, effects),
            game.Players, effects, game.Services.AttackRestrictions);
    }

    internal static CombatPlan Attack(Permanent wall, object defender) => new([new(wall, defender)]);
}
