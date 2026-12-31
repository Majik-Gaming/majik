using Majik.Bot;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players.Agents;
using Majik.Core.Stack;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.WholeCards;

[Trait("NotAGuard", "plays the released cards in seeded bot games")]
public sealed class PreventionAndKickerBotGames
{
    private const string Cohort = "Majik.Core.Api.Tests/Definitions/released-cards/damage-prevention-and-kicked-spells.txt";

    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 2)]
    [InlineData(false, 4)]
    [InlineData(true, 4)]
    public async Task BothBotsUseAnUntapShieldOnTheGreaterThreat(bool desktop, int seats)
    {
        using var game = Table.New(atLeast: seats);
        var you = game.Alice;
        var foe = game.Players[^1];
        var maze = game.Place(you, "Maze of Ith");
        var small = (Permanent)game.Place(foe, "Hill Giant");
        var large = (Permanent)game.Place(foe, "Colossal Dreadmaw");
        you.SetLifeTotal(7);
        game.SetTurn(foe, StepStateType.DeclareBlockers);
        LiveAttack.Declare(foe, you, small, large);
        LiveAttack.NoBlocks(foe);
        small.Tap();
        large.Tap();
        var uses = game.Record<AbilityActivatedEvent>();
        var targets = new List<object>();
        game.Services.EventBus.Subscribe<AbilityActivatedEvent>(activation =>
            targets.AddRange(OntoTheStack.TargetsOf(activation.Ability)));
        game.SetAgent(you, Agent(game, desktop));

        await game.ResolveAsync();

        Assert.Same(maze, Assert.Single(uses).Ability.Source);
        Assert.Same(large, Assert.Single(targets));
    }

    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 2)]
    [InlineData(false, 4)]
    [InlineData(true, 4)]
    public async Task BothBotsLetTheirWinningAttackerDealDamage(bool desktop, int seats)
    {
        using var game = Table.New(atLeast: seats);
        var you = game.Alice;
        var foe = game.Players[^1];
        var maze = game.Place(you, "Maze of Ith");
        var attacker = (Permanent)game.Place(you, "Serra Angel");
        var blocker = (Permanent)game.Place(foe, "Wind Drake");
        game.SetTurn(you, StepStateType.DeclareBlockers);
        LiveAttack.Declare(you, foe, attacker);
        LiveAttack.Block(blocker, attacker);
        var uses = game.Record<AbilityActivatedEvent>();
        game.SetAgent(you, Agent(game, desktop));

        await game.ResolveAsync();

        Assert.DoesNotContain(uses, activation => ReferenceEquals(activation.Ability.Source, maze));
    }

    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 2)]
    [InlineData(false, 4)]
    [InlineData(true, 4)]
    public async Task BothBotsDevelopManaBeforePlayingALandWithoutMana(bool desktop, int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(new TestSeat(), new TestSeat(), seed: 7550);
        var you = game.Alice;
        var maze = game.Place(you, "Maze of Ith", ZoneType.Hand);
        var forest = game.Place(you, "Forest", ZoneType.Hand);
        game.Place(you, "Grizzly Bears", ZoneType.Hand);
        game.SetTurn(you, StepStateType.PreCombatMain);
        var agent = Agent(game, desktop);
        game.SetAgent(you, agent);

        var action = Assert.IsType<PriorityAction.PlayLand>(await agent.ChoosePriorityActionAsync(game.Context(you)));
        Assert.Same(forest, action.Land);
        Assert.Equal(ZoneType.Hand, maze.Zone);
    }

    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 2)]
    [InlineData(false, 4)]
    [InlineData(true, 4)]
    public async Task BothAgentsFinishWithRepeatedCopies(bool desktopFirst, int seats)
    {
        var names = Ratchet.Rows(Ratchet.Working.Read(Cohort)).Select(row => row[0]).ToArray();
        Assert.NotEmpty(names);
        var failures = new List<string>();
        foreach (var name in names)
        {
            if (!CardImplementation.IsPlayable(name, out var refusal))
            {
                failures.Add($"{name}: {refusal}");
                continue;
            }
            try { await ModalTriggersAndDamageBotGames.Play(name, desktopFirst, seats, includeColorless: true); }
            catch (Xunit.Sdk.XunitException failure) { failures.Add(failure.Message); }
        }
        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }

    private static IPlayerAgent Agent(TestGame game, bool desktop) => desktop
        ? new BotPlayerAgent(game.Alice, new BotConfig("Release", RandomSeed: 7550, Strategy: "heuristic"))
        : new HeuristicBotAgent();
}
