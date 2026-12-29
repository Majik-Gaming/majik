using FluentAssertions;
using Majik.Bot.Combat;
using Majik.Bot.Evaluation;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests;

/// <summary>What the bots expect of a block once flanking and rampage have resolved (CR 702.23b, 702.25a).</summary>
public sealed class BlockKeywordForecastTests
{
    // CR 702.19b, 702.23b: a 6/4 with trample and rampage 2 is 8/6 behind two blockers, so 2 of its damage goes past them.
    [Theory]
    [InlineData(1, 3)]
    [InlineData(2, 2)]
    [InlineData(3, 1)]
    public void ATramplerWithRampageGetsThroughMoreBlockers(int blockers, int through)
    {
        using var game = new TestGame();
        var attacker = (Permanent)game.Place(game.Alice, "Craw Giant");
        var blocks = Enumerable.Range(0, blockers)
            .Select(_ => new BlockerDeclaration((Permanent)game.Place(game.Bob, "Hill Giant"), attacker)).ToArray();

        SurvivalBlocks.Through(attacker, blocks).Should().Be(through);
    }

    // The giant attacks a planeswalker, so letting both through leaves 3 life. A 6/1 that blocks the knight dies before damage.
    [Fact]
    public void EveryPlanOfOneCombatIsScoredAlike()
    {
        using var game = new TestGame();
        var knight = (Permanent)game.Place(game.Alice, "Benalish Cavalry");
        var giant = (Permanent)game.Place(game.Alice, "Hill Giant");
        var blocker = (Permanent)game.Place(game.Bob, "Ball Lightning");
        BlockPlan[] plans = [BlockPlan.None, new([new(blocker, knight)])];

        BlockCombatEval.PickBest(plans, [knight, giant], 5, ArchetypeWeights.Default, new HashSet<Permanent> { knight })
            .Blockers.Should().BeEmpty();
    }

    // CR 702.25a, 702.79a: a creature that returns when it dies is worth a trade, but the 2/2 behind flanking is a 1/1 and kills nothing.
    [Theory]
    [InlineData("Grizzly Bears", "Putrid Goblin", true)]
    [InlineData("Benalish Cavalry", "Putrid Goblin", false)]
    [InlineData("Benalish Cavalry", "Safehold Elite", false)]
    [InlineData("Benalish Cavalry", "Kitchen Finks", true)]
    public async Task ACreatureThatReturnsBlocksOnlyWhereItStillKillsTheAttacker(string attacks, string blocks, bool trades)
    {
        using var game = new TestGame(new(Deck: ["Wastes"]), new(Deck: ["Wastes"]));
        var attacker = (Permanent)game.Place(game.Alice, attacks);
        attacker.ClearSummoningSickness();
        var blocker = (Permanent)game.Place(game.Bob, blocks);
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(attacker, game.Bob)]));
        game.SetAgent(game.Bob, BotSeat.Create(game.Bob, "Default", seed: 7));
        var declared = game.Record<CreatureBlocksEvent>();

        await game.RunTurnAsync(game.Alice);

        declared.Should().HaveCount(trades ? 1 : 0);
        attacker.Zone.Should().Be(trades ? ZoneType.Graveyard : ZoneType.Battlefield);
        blocker.IsPresentOnBattlefield.Should().BeTrue();
        blocker.Counters.Count(CounterType.MinusOneMinusOne).Should().Be(trades ? 1 : 0);
    }

    // CR 611.3a, 702.25a: behind flanking the 2/4 is a 1/3 and doesn't kill the 2/2. A bonus for attacking is no reason to stay home.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACreatureWithFlankingStillAttacksBesideAnAttackBonus(int seats)
    {
        using var game = new TestGame(carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);
        game.Place(game.Alice, "Orcish Oriflamme");
        var knight = (Permanent)game.Place(game.Alice, "Benalish Cavalry");
        knight.ClearSummoningSickness();
        foreach (var player in game.Players)
        {
            game.Place(player, "Forest", ZoneType.Library);
            if (player != game.Alice) game.Place(player, new Creature("Guard", "", 2, 4));
        }
        game.SetTurn(game.Alice, StepStateType.DeclareAttackers);
        using var scope = game.Game.EnterScope();
        var request = new AttackRequest(game.Alice, [knight], game.Players, game.Services.Effects, game.Services.AttackRestrictions);

        var plan = await new HeuristicBotAgent().DeclareAttackersAsync(game.Context(game.Alice).Declaring(request), request.Eligible);

        plan.Attackers.Should().ContainSingle(attack => attack.Attacker == knight);
    }

    [Fact]
    public void ACreatureWithoutThemCostsTheForecastNothing()
    {
        using var game = new TestGame();
        var bears = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        BlockKeywordForecast.CanChangeCombat(bears).Should().BeFalse();

        AllocationMeasurement.MeasureBytes(() => { BlockKeywordForecast.CanChangeCombat(bears); }).RequireClean().Should().Be(0);
    }
}
