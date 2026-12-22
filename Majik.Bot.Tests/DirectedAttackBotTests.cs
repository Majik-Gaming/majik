using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests;

/// <summary>Both bots obey "attacks that player this combat if able" (CR 508.1d).</summary>
public sealed class DirectedAttackBotTests
{
    [Theory]
    [InlineData(3, false)]
    [InlineData(3, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task TheBotAttacksTheChosenPlayer(int seats, bool search)
    {
        var deck = new TestSeat(Deck: ["Forest", "Forest", "Forest", "Forest", "Forest", "Forest"]);
        using var game = new TestGame(deck, deck, deck, dave: seats == 4 ? deck : null);
        var chosen = game.Players[seats - 1];
        var creature = game.Place(game.Alice, new Creature("Test creature", "", 2, 2));
        game.Services.EventBus.Subscribe<StepStartedEvent>(step =>
        {
            if (step.StepType == StepStateType.BeginningOfCombat && ReferenceEquals(step.Player, game.Alice))
                game.Services.Effects.Register(RuleEffects.MustAttackPlayerThisCombat(creature, chosen));
        });
        var config = search
            ? new BotConfig("Burn", Strategy: "mcts", MaxMctsIterations: 16, SearchConcurrency: 1)
            : new BotConfig("Burn");
        game.SetAgent(game.Alice, new BotPlayerAgent(game.Alice, config));
        var attacks = game.Record<CreatureAttacksEvent>();

        await game.PlayOnAsync(game.Alice, turn: 2, lastTurn: 2);

        attacks.Should().ContainSingle().Which.DefendingPlayerOrPlaneswalker.Should().BeSameAs(chosen);
    }
}
