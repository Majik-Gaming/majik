using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class AnglerTurtleThreeSeatTests
{
    [Fact]
    [ThreeSeatProof("Angler Turtle", 2, OpponentWordings.AnOpponent)]
    public async Task EitherOpponentMustAttackAndTheControllerMayDecline()
    {
        using var game = new TestGame(carol: new());
        var turtle = (Permanent)game.Place(game.Carol, "Angler Turtle");
        turtle.ClearSummoningSickness();
        var controller = Request(game.Carol);
        Assert.Equal(0, controller.RequirementsToObey);
        Assert.Null(controller.Check(CombatPlan.None));

        var turn = 2;
        foreach (var player in new[] { game.Alice, game.Bob })
        {
            var creature = (Permanent)game.Place(player, "Grizzly Bears");
            creature.ClearSummoningSickness();
            var request = Request(player);
            Assert.Equal([creature], request.MustAttack);
            Assert.NotNull(request.Check(CombatPlan.None));
            foreach (var defender in game.Players.Where(defender => defender != player))
                Assert.Null(request.Check(new CombatPlan([new(creature, defender)])));
            game.Script(player).QueueAttackers(new CombatPlan([new(creature, game.Carol)]));
            await game.PlayOnAsync(player, turn, turn);
            turn++;
        }

        Assert.Equal(16, game.Carol.LifeTotal);

        AttackRequest Request(Player player) => new(player,
            CombatDeclarationRules.EligibleAttackers(player, game.Players, game.Services.Effects), game.Players,
            game.Services.Effects, game.Services.AttackRestrictions);
    }
}
