using FluentAssertions;
using Majik.Bot.Combat;
using Majik.Bot.Evaluation;
using Majik.Bot.Search;
using Majik.Core.Api.BotReplay;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Players.Agents;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.TestSupport;
using Xunit;
using BlockerDeclaration = Majik.Core.Players.Agents.BlockerDeclaration;

namespace Majik.Bot.Tests.Search;

public sealed class SharedBlockerTests
{
    [Theory]
    [InlineData("heuristic", false)]
    [InlineData("mcts", false)]
    [InlineData("mcts", true)]
    public async Task PalaceGuardSavesTheBotFromThreeSameNameAttackers(string strategy, bool rootSearch)
    {
        var library = Enumerable.Repeat("Plains", 15).ToArray();
        using var game = new TestGame(alice: new(Deck: library), bob: new(1, library));
        var attackers = Enumerable.Range(0, 3).Select(_ => (Permanent)game.Place(game.Alice, "Memnite")).ToArray();
        var guard = (Permanent)game.Place(game.Bob, "Palace Guard");
        game.Script(game.Alice).QueueAttackers(new CombatPlan(attackers.Select(a => new AttackerDeclaration(a, game.Bob)).ToArray()));
        var config = new BotConfig("Default", Strategy: strategy, RandomSeed: 7, RootBlockSearch: rootSearch,
            PrioritySearchEnabled: false, MaxMctsIterations: 12);
        game.SetAgent(game.Bob, new BotPlayerAgent(game.Bob, config));
        var pairs = game.Record<CreatureBlocksEvent>();

        await game.RunTurnAsync(game.Alice);

        pairs.Should().HaveCount(3).And.OnlyContain(pair => ReferenceEquals(pair.Blocker, guard));
        pairs.Select(pair => pair.BlockedAttacker).Should().BeEquivalentTo(attackers);
        game.Bob.LifeTotal.Should().Be(1);
    }

    [Fact]
    public async Task BlockForecastKeepsTheBotAliveWhenAnotherAttackerHitsItsPlaneswalker()
    {
        using var game = new TestGame(alice: new(Deck: ["Plains"]), bob: new(Life: 1));
        var attackers = Enumerable.Range(0, 3).Select(_ => (Permanent)game.Place(game.Alice, "Memnite")).ToArray();
        var flyer = (Permanent)game.Place(game.Alice, "Storm Crow");
        var walker = game.Place(game.Bob, new Planeswalker("Planeswalker", "{1}", 3));
        var guard = (Permanent)game.Place(game.Bob, "Palace Guard");
        game.Script(game.Alice).QueueAttackers(new CombatPlan(attackers.Select(a => new AttackerDeclaration(a, game.Bob))
            .Append(new AttackerDeclaration(flyer, walker)).ToArray()));
        game.SetAgent(game.Bob, new BotPlayerAgent(game.Bob, new BotConfig("Default", Strategy: "mcts",
            RootBlockSearch: false, PrioritySearchEnabled: false)));
        var pairs = game.Record<CreatureBlocksEvent>();

        await game.RunTurnAsync(game.Alice);

        pairs.Should().HaveCount(3).And.OnlyContain(pair => ReferenceEquals(pair.Blocker, guard));
        game.Bob.LifeTotal.Should().Be(1);
    }

    [Fact]
    public async Task BotCanDeclineAnAffordableCostOnItsSharedBlockRequirement()
    {
        using var game = new TestGame(alice: new(Deck: ["Plains"]));
        var first = (Permanent)game.Place(game.Alice, "Hill Giant");
        var second = (Permanent)game.Place(game.Alice, "Hill Giant");
        var knight = (Permanent)game.Place(game.Bob, "Knight of Sorrows");
        var mana = (Permanent)game.Place(game.Bob, "Plains");
        game.Services.Effects.Register(RuleEffects.BlockEachAttackerThisTurn(knight));
        game.Services.AttackRestrictions.Register(BlockCost.PerBlocker(b => b == knight ? 1 : 0));
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(first, game.Bob), new(second, game.Bob)]));
        game.SetAgent(game.Bob, new BotPlayerAgent(game.Bob, new BotConfig("Default")));
        var blocks = game.Record<CreatureBlocksEvent>();

        await game.RunTurnAsync(game.Alice);

        blocks.Should().BeEmpty();
        mana.IsTapped.Should().BeFalse();
        game.Bob.LifeTotal.Should().Be(14);
    }

    [Fact]
    public void SearchReservesTheLegalDefaultAndSurvivalPlanAheadOfSingles()
    {
        using var game = new TestGame(bob: new(Life: 1));
        var attackers = Enumerable.Range(0, 60).Select(_ => (Permanent)game.Place(game.Alice, "Memnite")).ToArray();
        var guard = (Permanent)game.Place(game.Bob, "Palace Guard");
        var knight = (Permanent)game.Place(game.Bob, "Knight of Sorrows");
        var blockers = new[] { guard, knight };
        game.Services.Effects.Register(RuleEffects.BlockEachAttackerThisTurn(knight));
        var request = new BlockRequest(game.Bob, attackers, blockers, game.Services.Effects);

        var moves = SearchAgent.BuildBlockerMoves(game.Context(game.Bob).Declaring(request), attackers, blockers);

        moves.Count.Should().BeLessThanOrEqualTo(50);
        moves.Select(move => move.Key).Should().OnlyHaveUniqueItems();
        moves[0].BlockPlan!.Blockers.Should().Equal(request.Default.Blockers);
        moves.Should().Contain(move => move.BlockPlan!.Blockers.Select(pair => pair.Attacker).Distinct().Count() == 60);
        moves.Should().OnlyContain(move => request.Check(move.BlockPlan!) == null);
    }

    [Fact]
    public void AttackForecastCountsTheSharedBlockOnBothAttackers()
    {
        using var game = new TestGame(bob: new(Life: 1));
        var attackers = Enumerable.Range(0, 2).Select(_ => (Permanent)game.Place(game.Alice, "Memnite")).ToArray();
        game.Place(game.Bob, "Palace Guard");

        var plan = new CombatPolicy(ArchetypeWeights.Default).PickAttackers(game.Context(game.Alice), game.Alice, attackers);

        plan.Attackers.Should().BeEmpty();
    }

    [Fact]
    public void SharedBlockMoveReplaysIntoFreshSandboxesWithDistinctSameNamePairs()
    {
        var library = Enumerable.Repeat("Plains", 15).ToArray();
        using var game = new TestGame(alice: new(Deck: library), bob: new(1, library));
        var attackers = Enumerable.Range(0, 3).Select(_ => (Permanent)game.Place(game.Alice, "Memnite")).ToArray();
        var guard = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var equipment = (Permanent)game.Place(game.Bob, "Echo Circlet");
        equipment.AttachTo(guard);
        game.Services.Effects.Register(RuleEffects.AdditionalBlocksThisTurn(guard, 1));
        var fork = GameStateCloner.Clone(game.Players);
        using (fork.Players[0].Game!.EnterScope())
        {
            var localGuard = (Permanent)fork.CardMap[guard.InstanceId];
            fork.Effects!.BlockingCapacity(localGuard).Should().Be(3);
            ((Permanent)fork.CardMap[equipment.InstanceId]).Unattach();
            fork.Effects.BlockingCapacity(localGuard).Should().Be(2);
        }
        game.Services.Effects.BlockingCapacity(guard).Should().Be(3);
        LiveAttack.Declare(game.Alice, game.Bob, attackers);
        var root = SimState.Capture(game.Players, game.Alice, 3, PhaseStateType.Combat, game.Bob, attackersDeclared: true);
        var simulator = new EngineSimulator(ArchetypeWeights.Default);
        var decision = simulator.Advance(root, []);
        var moves = decision.LegalMoves;
        moves.Where(m => m.BlockPlan?.Blockers.Count == 1).Should().HaveCount(3);
        var shared = moves.Single(m => m.BlockPlan?.Blockers.Count == 3);
        var noBlock = moves.Single(m => m.BlockPlan?.Blockers.Count == 0);
        shared.BlockPlan!.Blockers.Should().OnlyContain(pair =>
            pair.Blocker.InstanceId == guard.InstanceId && !ReferenceEquals(pair.Blocker, guard));
        var encoded = BotDecisionCodec.EncodeBlockers(shared.BlockPlan);
        var live = BotDecisionCodec.DecodeBlockers(encoded, attackers, [guard]);
        live.Blockers.Should().OnlyContain(pair => ReferenceEquals(pair.Blocker, guard));
        live.Blockers.Select(pair => pair.Attacker).Should().BeEquivalentTo(attackers);

        var value = simulator.Rollout(root, [shared], depthTurns: 0);
        value.Should().BeGreaterThan(simulator.Rollout(root, [noBlock], depthTurns: 0));
        simulator.Rollout(root, [shared], depthTurns: 0).Should().Be(value);
    }

    [Theory]
    [InlineData(false, 1, 7)]
    [InlineData(true, 2, 0)]
    public void ForecastSpendsOneDamageBudgetPerStepAndCountsOneSharedCasualty(
        bool firstStrike, int attackersLost, int blockerPowerLost)
    {
        using var game = new TestGame();
        var attackers = Enumerable.Range(0, 2).Select(_ => (Permanent)game.Place(game.Alice, new Creature("Attacker", "{1}", 2, 2))).ToArray();
        var guard = game.Place(game.Bob, new Creature("Guard", "{1}", firstStrike ? 4 : 3, firstStrike ? 3 : 4));
        if (firstStrike) guard.AddAbility(new Majik.Core.Abilities.KeywordAbility("First strike"));
        var plan = new BlockPlan(attackers.Select(a => new BlockerDeclaration(guard, a)).ToArray());

        BlockCombatEval.ProjectDamage(plan, attackers).Should().Be((0, 4 * attackersLost, blockerPowerLost));
    }
}
