using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>CR 510.1a, 510.4, 613.11. The rule is asked as each step assigns: a source that died, left with its owner or
/// turned face down no longer gives it, and the form of the damage follows the amount assigned.</summary>
public sealed class CombatDamageByToughnessSourceLossTests
{
    [Fact]
    public async Task ASourceKilledInTheFirstStepNoLongerRulesTheSecond()
    {
        using var game = new TestGame(alice: new(Deck: ["Forest"]));
        var doran = (Permanent)game.Place(game.Alice, "Doran, the Siege Tower");
        var normal = Body(game, game.Alice, 1, 4);
        var striker = Body(game, game.Bob, 1, 5, "First strike");
        var damage = game.Record<CombatDamageDealtEvent>();
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(doran, game.Bob), new(normal, game.Bob)]));
        game.Script(game.Bob).QueueBlockers(new BlockPlan([new(striker, doran)]));

        await game.RunTurnAsync(game.Alice);

        Assert.Equal(ZoneType.Graveyard, doran.Zone);
        Assert.Equal(5, Assert.Single(damage, e => e.SourceCard == striker).Amount);
        Assert.DoesNotContain(damage, e => e.SourceCard == doran);
        Assert.Equal(1, Assert.Single(damage, e => e.SourceCard == normal).Amount);
        Assert.Equal(19, game.Bob.LifeTotal);
    }

    [Fact]
    public async Task ASourceThatLeavesWithItsOwnerBetweenTheStepsNoLongerRulesTheSecond()
    {
        using var game = new TestGame(alice: new(Deck: ["Forest"]), carol: new());
        game.Place(game.Carol, "Doran, the Siege Tower");
        var striker = Body(game, game.Alice, 1, 4, "Double strike");
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(striker, game.Bob)]));
        game.Script(game.Alice).QueuePriorityAt(StepStateType.CombatDamage, ctx =>
        {
            Assert.Equal(16, game.Bob.LifeTotal);
            _ = game.Game.ConcedeWhenNextChecked(game.Carol);
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(game.Alice);

        Assert.True(game.Carol.HasLost);
        Assert.Equal(15, game.Bob.LifeTotal);
    }

    [Fact]
    public async Task InfectAndToxicFollowTheAssignedToughness()
    {
        using var game = new TestGame(alice: new(Deck: ["Forest"]));
        game.Place(game.Alice, "Belligerent Brontodon");
        var infect = Body(game, game.Alice, 0, 3, "Infect");
        var toxic = (Permanent)game.Place(game.Alice, "Crawling Chorus");
        game.Services.Effects.Register(PtEffects.BecomesPt(toxic, 0, 2));
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(infect, game.Bob), new(toxic, game.Bob)]));

        await game.RunTurnAsync(game.Alice);

        Assert.Equal(4, game.Bob.PoisonCounters);
        Assert.Equal(18, game.Bob.LifeTotal);
    }

    [Fact]
    public void AFaceDownSourceGivesNoRuleAndAnotherMatchKeepsTheAmount()
    {
        using var game = new TestGame(carol: new());
        // The first rule registered does not match Alice's creature. The second does.
        var brontodon = (Permanent)game.Place(game.Bob, "Belligerent Brontodon");
        var doran = (Permanent)game.Place(game.Alice, "Doran, the Siege Tower");
        var mine = Body(game, game.Alice, -2, 4, "Double strike");
        var theirs = Body(game, game.Bob, 5, 1);
        Assert.Equal((4, 8, 1), (mine.CombatDamagePower(), CombatDamageAssignment.EstimateUnblockedDamage(mine), theirs.CombatDamagePower()));

        doran.MarkFaceDown();
        Assert.Equal((0, 0, 1), (mine.CombatDamagePower(), CombatDamageAssignment.EstimateUnblockedDamage(mine), theirs.CombatDamagePower()));
        Assert.Equal(2, CombatDamageAssignment.EstimateUnblockedDamage(doran));

        game.Services.Effects.Register(ControlEffects.Gain(brontodon, game.Alice));
        Assert.Equal((4, 8, 5), (mine.CombatDamagePower(), CombatDamageAssignment.EstimateUnblockedDamage(mine), theirs.CombatDamagePower()));
        game.Services.Effects.Register(ControlEffects.Gain(theirs, game.Alice));
        Assert.Equal(1, theirs.CombatDamagePower());

        doran.TurnFaceUp();
        game.Services.Zones.MoveCard(brontodon, ZoneType.Battlefield, ZoneType.Graveyard);
        Assert.Equal((4, 1), (mine.CombatDamagePower(), theirs.CombatDamagePower()));
    }

    [Fact]
    public async Task AMenaceAttackerDividesItsToughnessBetweenTwoBlockers()
    {
        using var game = new TestGame(alice: new(Deck: ["Forest"]));
        game.Place(game.Alice, "Belligerent Brontodon");
        var attacker = Body(game, game.Alice, 0, 5, "Menace");
        var first = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var second = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var damage = game.Record<CombatDamageDealtEvent>();
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(attacker, game.Bob)]));
        game.Script(game.Bob).QueueBlockers(new BlockPlan([new(first, attacker), new(second, attacker)]));

        await game.RunTurnAsync(game.Alice);

        Assert.Equal(5, damage.Where(e => e.SourceCard == attacker).Sum(e => e.Amount));
        Assert.Equal((ZoneType.Graveyard, ZoneType.Graveyard, ZoneType.Battlefield), (first.Zone, second.Zone, attacker.Zone));
        Assert.Equal(20, game.Bob.LifeTotal);
    }

    private static Permanent Body(TestGame game, Players.Player seat, int power, int toughness, string? keyword = null)
    {
        var body = (Permanent)game.Place(seat, "Giant Spider");
        game.Services.Effects.Register(PtEffects.BecomesPt(body, power, toughness));
        if (keyword is not null) game.Services.Effects.Register(AbilityEffects.Grant(body, keyword));
        return body;
    }
}
