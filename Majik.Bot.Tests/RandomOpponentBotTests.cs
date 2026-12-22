using FluentAssertions;
using Majik.Bot.Evaluation;
using Majik.Bot.Search;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players;
using Majik.Core.Random;
using Majik.Core.StateMachine;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests;

/// <summary>"Choose an opponent at random. This creature attacks that player" with the live bots (CR 508.1d, 608.2d).</summary>
public sealed class RandomOpponentBotTests
{
    private const string Ruhan = "Ruhan of the Fomori";

    private static TestGame Table(int seats)
    {
        var deck = new TestSeat(Deck: ["Forest", "Forest", "Forest", "Forest", "Forest", "Forest"]);
        return new TestGame(deck, deck, deck, dave: seats == 4 ? deck : null);
    }

    private static List<Player> Named(TestGame game, Permanent source) => game.Players
        .Where(player => game.Services.Effects.DirectedAttacksObeyed(source, player) > 0).ToList();

    [Theory]
    [InlineData(3, false)]
    [InlineData(3, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task TheBotAttacksTheOpponentChosen(int seats, bool search)
    {
        using var game = Table(seats);
        var ruhan = (Creature)game.Place(game.Alice, Ruhan);
        ruhan.ClearSummoningSickness();
        var config = search
            ? new BotConfig("Burn", Strategy: "mcts", MaxMctsIterations: 16)
            : new BotConfig("Burn");
        game.SetAgent(game.Alice, new BotPlayerAgent(game.Alice, config));
        var chosen = new List<Player>();
        game.Services.EventBus.Subscribe<Majik.Core.Events.StepStartedEvent>(step =>
        {
            if (step.StepType == StepStateType.DeclareAttackers) chosen.AddRange(Named(game, ruhan));
        });
        var attacks = game.Record<CreatureAttacksEvent>();

        await game.PlayOnAsync(game.Alice, turn: 2, lastTurn: 2);

        attacks.Should().ContainSingle().Which.DefendingPlayerOrPlaneswalker
            .Should().BeSameAs(chosen.Should().ContainSingle().Which);
    }

    /// <summary>The attack search resumes a copy in the combat phase. The beginning of combat step has happened, so the
    /// ability does not trigger again there and the copy has the one requirement the live game has.</summary>
    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    public async Task TheSearchCopyDoesNotChooseASecondOpponent(int seats)
    {
        for (var seed = 1; seed <= 4; seed++)
        {
            using var game = Table(seats);
            var ruhan = (Creature)game.Place(game.Alice, Ruhan);
            ruhan.ClearSummoningSickness();
            game.SetTurn(game.Alice);
            await game.BeginStepAsync(StepStateType.BeginningOfCombat);
            var live = Assert.Single(Named(game, ruhan));
            var next = game.Players[0];
            var sim = new EngineSimulator(ArchetypeWeights.ForArchetype("Burn"));
            var root = SimState.Capture(game.Players, game.Alice, turnNumber: seed, phase: PhaseStateType.Combat,
                searchedSeat: game.Alice);

            var (decision, sandbox) = sim.AdvanceWithSandbox(root, []);

            decision.Kind.Should().Be(SimDecisionKind.DeclareAttackers);
            var copy = (Permanent)sandbox.State.CardMap[ruhan.InstanceId];
            var named = sandbox.Game.Players
                .SelectMany(player => Enumerable.Repeat(player.Id,
                    sandbox.Game.Services.Effects.DirectedAttacksObeyed(copy, player)));
            named.Should().Equal([live.Id], next.Name);
        }
    }
}
