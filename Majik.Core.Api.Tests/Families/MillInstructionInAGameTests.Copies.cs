using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Decisions;
using Majik.Core.Effects;
using Majik.Core.Primitives;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Stack;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class MillInstructionInAGameTests
{
    [Fact]
    public async Task ACopyKeepsTheChosenPlayerAndAsksTheCopysController()
    {
        using var game = await ErasureWaiting();
        var stack = game.Services.Stack;
        var original = Assert.Single(stack.TargetableEntries().OfType<StackEntry>(), entry => entry.Object is TriggeredAbility);
        var copyController = game.Players.Last();
        using (game.Game.EnterScope())
        {
            var copy = OntoTheStack.TryCopyTrigger(stack, original, copyController, game.Services.EventBus);
            Assert.NotNull(copy);
            Assert.Same(copyController, copy.Controller);
        }
        game.Script(game.Alice).QueueYesNo(false);
        game.Script(copyController).QueueYesNo(true);
        var seen = new DecisionLog();
        seen.Attach(game.Game);
        await game.ResolveAsync();

        Assert.Equal(new[] { copyController, game.Alice }, seen.Entries.Select(entry => entry.Decision).OfType<YesNo>().Select(ask => ask.For));
        Assert.Empty(game.Script(copyController).TargetRequestsSeen);
        Assert.Single(game.Carol.Zones.Graveyard.GetCards());
    }

    [Fact]
    public async Task AnOptionalMillOnTheStackCanMakeDifferentChoicesInTwoForks()
    {
        using var game = await ErasureWaiting();
        foreach (var yes in new[] { false, true })
        {
            var fork = SandboxGame.From(game.Players, new GameRandom(17), _ =>
            {
                var agent = new ScriptedAgent { PlainAnswers = true };
                agent.QueueYesNo(yes);
                return agent;
            }, game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);
            Assert.Empty(fork.State.StackCopyIssues);
            using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync();
            Assert.Equal(yes ? 1 : 0, fork.State.PlayerFor(game.Carol).Zones.Graveyard.Count);
        }
        Assert.Empty(game.Carol.Zones.Graveyard.GetCards());
    }

    private static async Task<TestGame> ErasureWaiting()
    {
        const string name = "Jace's Erasure";
        var game = new TestGame(carol: new(), dave: new(), definitions: Definition(name));
        game.Place(game.Alice, name);
        game.Place(game.Alice, "Island", ZoneType.Library);
        game.Place(game.Carol, "Forest", ZoneType.Library);
        game.Script(game.Alice).QueueTargets([game.Carol]);
        game.SetTurn(game.Alice);
        using (game.Game.EnterScope()) Fx.DrawCardsForTests(game.Alice, 1);
        await DefendingPlayerDamageInAGameTests.Announce(game, game.Alice);
        return game;
    }
}
