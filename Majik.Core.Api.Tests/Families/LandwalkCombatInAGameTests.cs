using FluentAssertions;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.TestSupport;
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

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SwampwalkQueriesInEitherOrderUseTheDefenderOfEachAttack(bool swampFirst)
    {
        using var game = Table.New(Variant.ThreeSeats, ScenarioKit.Library);
        var atBob = (Permanent)game.Place(game.Alice, "Anaconda");
        var atCarol = (Permanent)game.Place(game.Alice, "Anaconda");
        atBob.ClearSummoningSickness();
        atCarol.ClearSummoningSickness();
        var bobBlocker = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var carolBlocker = (Permanent)game.Place(game.Carol, "Grizzly Bears");
        game.Place(game.Bob, "Swamp");
        game.Place(game.Carol, "Forest");
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(atBob, game.Bob), new(atCarol, game.Carol)]));

        var attempts = new[]
        {
            (Seat: game.Bob, Attacker: atBob, Blocker: bobBlocker, Allowed: false),
            (Seat: game.Carol, Attacker: atCarol, Blocker: carolBlocker, Allowed: true),
        };
        if (!swampFirst) Array.Reverse(attempts);
        var checkedPairs = new List<bool>();
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            var combat = game.Game.Combat!;
            var effects = game.Services.Effects;
            var answers = DeclarationAnswers.ForOneOffer();
            foreach (var (seat, attacker, blocker, allowed) in attempts)
            {
                var attackers = combat.AttackingCreatures(seat);
                attackers.Should().Equal([attacker]);
                bool? unblockable = null;
                var offered = BlockLegality.OfferedPair(blocker, attacker, effects, ref unblockable, ref answers);
                offered.Should().Be(allowed);
                var request = new BlockRequest(seat, attackers, [blocker], effects);
                (request.Check(new BlockPlan([new(blocker, attacker)])) is null).Should().Be(allowed);
                checkedPairs.Add(offered);
            }
            return PriorityAction.Pass;
        });

        game.Script(game.Bob).QueueBlockers(BlockPlan.None);
        game.Script(game.Carol).QueueBlockers(new BlockPlan([new(carolBlocker, atCarol)]));
        var blocks = game.Record<CreatureBlocksEvent>();
        await game.RunTurnAsync(game.Alice);

        checkedPairs.Should().Equal(attempts.Select(attempt => attempt.Allowed));
        var block = blocks.Should().ContainSingle().Subject;
        block.Blocker.Should().BeSameAs(carolBlocker);
        block.BlockedAttacker.Should().BeSameAs(atCarol);
        game.Bob.LifeTotal.Should().Be(17);
        game.Carol.LifeTotal.Should().Be(20);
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

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AtFourSeatsEachAttackerIsJudgedByItsOwnDefenderAndItsCurrentAbilities(bool loseAll)
    {
        TestSeat Seat() => new(Deck: ScenarioKit.Library);
        using var game = new TestGame(Seat(), Seat(), Seat(), dave: Seat());
        var dave = game.Players[3];
        var defenders = new[] { game.Bob, game.Carol, dave };
        var attackers = new List<Permanent>();
        var blockers = new List<Permanent>();
        foreach (var defender in defenders)
        {
            var attacker = (Permanent)game.Place(game.Alice, "Anaconda");
            attacker.ClearSummoningSickness();
            attackers.Add(attacker);
            blockers.Add((Permanent)game.Place(defender, "Wall of Stone"));
            game.Place(defender, ReferenceEquals(defender, dave) ? "Forest" : "Swamp");
        }
        // CR 613.1f: the attacker facing Carol's Swamp has no swampwalk once it loses it.
        game.Services.Effects.Register(loseAll
            ? AbilityEffects.LoseAllUntilEndOfTurn(attackers[1])
            : AbilityEffects.RemoveUntilEndOfTurn(attackers[1], "Swampwalk"));
        game.Script(game.Alice).QueueAttackers(new CombatPlan(
            [.. attackers.Select((attacker, i) => new AttackerDeclaration(attacker, defenders[i]))]));
        game.Script(game.Bob).QueueBlockers(BlockPlan.None);
        game.Script(game.Carol).QueueBlockers(new BlockPlan([new(blockers[1], attackers[1])]));
        game.Script(dave).QueueBlockers(new BlockPlan([new(blockers[2], attackers[2])]));
        var refused = false;
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            var request = new BlockRequest(game.Bob, game.Game.Combat!.AttackingCreatures(game.Bob), [blockers[0]], game.Services.Effects);
            refused = request.Check(new BlockPlan([new(blockers[0], attackers[0])])) is not null;
            return PriorityAction.Pass;
        });
        var blocks = game.Record<CreatureBlocksEvent>();
        await game.RunTurnAsync(game.Alice);

        refused.Should().BeTrue("Bob controls a Swamp");
        blocks.Select(block => (block.Blocker, block.BlockedAttacker)).Should().BeEquivalentTo(
            new[] { (blockers[1], attackers[1]), (blockers[2], attackers[2]) });
        defenders.Select(defender => defender.LifeTotal).Should().Equal(17, 20, 20);
    }
}
