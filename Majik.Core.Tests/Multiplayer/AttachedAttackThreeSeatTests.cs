using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class AttachedAttackThreeSeatTests
{
    [Fact]
    [ThreeSeatProof("Drossclaw", 3, OpponentWordings.EachOpponent)]
    public async Task BothOpponentsOfTheEquipmentControllerLoseLife()
    {
        using var game = new TestGame(alice: new(Deck: ["Forest"]), carol: new());
        var host = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var equipment = (Permanent)game.Place(game.Bob, "Drossclaw");
        host.ClearSummoningSickness();
        equipment.AttachTo(host);
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(host, game.Carol)]));

        await game.RunTurnAsync(game.Alice);

        // Carol also took 3 combat damage. Alice lost 1 even though she controlled the attacking creature.
        Assert.Equal(new[] { 19, 20, 16 }, game.Players.Select(seat => seat.LifeTotal));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [ThreeSeatProof("Ultima Weapon", 1, OpponentWordings.AnOpponent)]
    public async Task TheEquipmentControllerCanDestroyEitherOpponentsCreature(bool chooseHost)
    {
        using var game = new TestGame(alice: new(Deck: ["Forest"]), carol: new());
        var host = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var mine = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var other = (Permanent)game.Place(game.Carol, "Grizzly Bears");
        var equipment = (Permanent)game.Place(game.Bob, "Ultima Weapon");
        var target = chooseHost ? host : other;
        var survivor = chooseHost ? other : host;
        host.ClearSummoningSickness();
        equipment.AttachTo(host);
        game.Script(game.Bob).OtherTargets = prompt =>
        {
            Assert.Equivalent(new[] { host, other }, prompt.LegalCandidates, strict: true);
            return [target];
        };
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(host, game.Carol)]));

        await game.RunTurnAsync(game.Alice);

        Assert.Equal(ZoneType.Graveyard, target.Zone);
        Assert.Equal(ZoneType.Battlefield, survivor.Zone);
        Assert.Equal(ZoneType.Battlefield, mine.Zone);
    }
    [Theory]
    [ThreeSeatCase("Captain America's Shield", 3, OpponentWordings.DefendingPlayer, false)]
    [ThreeSeatCase("Grasp of the Hieromancer", 2, OpponentWordings.DefendingPlayer, false)]
    [ThreeSeatCase("Heart-Piercer Bow", 1, OpponentWordings.DefendingPlayer, true)]
    [ThreeSeatCase("Thunder Lasso", 3, OpponentWordings.DefendingPlayer, false)]
    public async Task TheHostAttackingTheThirdSeatOnlyOffersThatSeatsCreatures(string card, bool damage)
    {
        using var game = new TestGame(new(Deck: ["Forest"]), carol: new());
        var source = (Permanent)game.Place(game.Alice, card);
        var host = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var other = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var nondefender = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var defender = (Permanent)game.Place(game.Carol, "Grizzly Bears");
        source.AttachTo(host);
        var choices = 0;
        game.Script(game.Alice).OtherTargets = request =>
        {
            choices++;
            Assert.Same(defender, Assert.Single(request.LegalCandidates));
            return [defender];
        };
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(host, game.Carol), new(other, game.Bob)]));
        var checkedInCombat = false;
        game.Script(game.Alice).QueuePriorityAt(Majik.Core.StateMachine.StepStateType.DeclareBlockers, _ =>
        {
            Assert.Equal(damage ? 1 : 0, defender.MarkedDamage);
            Assert.Equal(!damage, defender.IsTapped);
            Assert.False(nondefender.IsTapped);
            Assert.Equal(0, nondefender.MarkedDamage);
            checkedInCombat = true;
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(game.Alice);
        Assert.Equal(1, choices);
        Assert.True(checkedInCombat);
    }

}
