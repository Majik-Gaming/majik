using FluentAssertions;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
public sealed class LandwalkCombatInAGameTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task SimultaneousDefendersReadTheirOwnLandsAtDeclaration(bool stealLand, bool attackPermanents)
    {
        using var game = Table.New(Variant.ThreeSeats, ScenarioKit.Library);
        var first = (Permanent)game.Place(game.Alice, "River Boa");
        var second = (Permanent)game.Place(game.Alice, "River Boa");
        first.ClearSummoningSickness();
        second.ClearSummoningSickness();
        var bobBlocker = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var carolBlocker = (Permanent)game.Place(game.Carol, "Grizzly Bears");
        var dual = (Permanent)game.Place(game.Carol, "Breeding Pool");
        object bobTarget = game.Bob;
        object carolTarget = game.Carol;
        if (attackPermanents)
        {
            bobTarget = game.Place(game.Bob, "Jace Beleren");
            game.Script(game.Alice).QueueChoice(_ => [game.Carol]);
            carolTarget = await game.EnterAsync(game.Alice, "Invasion of Gobakhan");
        }
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(first, bobTarget), new(second, carolTarget)]));
        if (stealLand)
        {
            game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
            {
                game.Services.Effects.Register(ControlEffects.Gain(dual, game.Bob));
                return PriorityAction.Pass;
            });
        }
        var blocks = game.Record<CreatureBlocksEvent>();
        var damage = game.Record<CombatDamageDealtEvent>();
        var bobPlan = new BlockPlan([new(bobBlocker, first)]);
        var carolPlan = new BlockPlan([new(carolBlocker, second)]);
        game.Script(game.Bob).QueueBlockers(stealLand ? BlockPlan.None : bobPlan);
        game.Script(game.Carol).QueueBlockers(stealLand ? carolPlan : BlockPlan.None);
        await game.RunTurnAsync(game.Alice);

        var block = blocks.Should().ContainSingle().Subject;
        block.Blocker.Should().BeSameAs(stealLand ? carolBlocker : bobBlocker);
        block.BlockedAttacker.Should().BeSameAs(stealLand ? second : first);
        var unblocked = stealLand ? first : second;
        var target = stealLand ? bobTarget : carolTarget;
        var hit = damage.Should().ContainSingle(hit => ReferenceEquals(hit.Source, unblocked)).Subject;
        ((object?)hit.TargetCard ?? hit.TargetPlayer).Should().BeSameAs(target);
        hit.Amount.Should().Be(2);
        dual.Owner.Should().BeSameAs(game.Carol);
        dual.Controller.Should().BeSameAs(stealLand ? game.Bob : game.Carol);
    }

    [Fact]
    public async Task RemovingBloodMoonBeforeBlocksRestoresIslandwalkAgainstANonbasicIsland()
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var attacker = Table.Of(game).Put("River Boa");
        var blocker = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        game.Place(game.Bob, "Steam Vents");
        var moon = (Permanent)game.Place(game.Alice, "Blood Moon");
        var request = new BlockRequest(game.Bob, [attacker], [blocker], game.Services.Effects);
        var plan = new BlockPlan([new(blocker, attacker)]);
        request.Check(plan).Should().BeNull("Blood Moon sets Steam Vents to Mountain");
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            ScenarioKit.Leave(game, moon);
            request.Check(plan).Should().Contain("islandwalk");
            return PriorityAction.Pass;
        });

        var fight = await KeywordLines.Fight(game, game.Alice, game.Bob, [attacker]);
        fight.Blocked(blocker, attacker).Should().BeFalse();
        fight.DealtBy(attacker, game.Bob).Should().Be(2);
    }

    [Fact]
    public void MatchingWalksAreCumulativeAndTakePrecedenceOverRequirements()
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var attacker = Table.Of(game).Put("Anaconda");
        var blocker = (Permanent)game.Place(game.Bob, "Mire Boa");
        var swamp = game.Place(game.Bob, "Swamp");
        game.Place(game.Bob, "Island");
        var effects = game.Services.Effects;
        effects.Register(AbilityEffects.Grant(attacker, "Swampwalk"));
        effects.Register(AbilityEffects.Grant(attacker, "Islandwalk"));
        attacker.AddAbility(new KeywordAbility(CombatAbilities.AllAbleBlockers, attacker, game.Alice));

        var request = new BlockRequest(game.Bob, [attacker], [blocker], effects);
        var plan = new BlockPlan([new(blocker, attacker)]);
        request.RequirementsToObey.Should().Be(0);
        request.Check(plan).Should().Contain("walk");
        request.Repair(plan).Blockers.Should().BeEmpty();
        var details = StateSnapshotter.KeywordsWithOrigins(attacker, viewer: null).Details;
        details.Should().Contain(keyword => keyword.Name == "Islandwalk" && keyword.Added && !keyword.Unproven);

        ScenarioKit.Leave(game, swamp);
        request.Check(plan).Should().Contain("islandwalk");
        var island = game.Bob.Zones.Battlefield.CardsView.Single(card => card.Name == "Island");
        ScenarioKit.Leave(game, island);
        request.RequirementsToObey.Should().Be(1);
        request.Check(plan).Should().BeNull();
        request.Default.Blockers.Should().Equal(plan.Blockers);
    }

    [Fact]
    public async Task ANewMatchingLandAfterBlocksLeavesTheBlockInPlace()
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var attacker = Table.Of(game).Put("River Boa");
        var blocker = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        // CR 509.1h: the legal block persists through a later change to the defending lands.
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            game.Place(game.Bob, "Island");
            return PriorityAction.Pass;
        });
        var fight = await KeywordLines.Fight(game, game.Alice, game.Bob, [attacker], (blocker, attacker));
        fight.Blocked(blocker, attacker).Should().BeTrue();
        fight.DealtBy(attacker, game.Bob).Should().Be(0);
        game.Bob.Zones.Battlefield.CardsView.Should().Contain(card => card.Name == "Island");
    }
}
