using FluentAssertions;
using Majik.Core.Decisions;
using Majik.Core.Players.Agents;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests.Invariants;

/// <summary>A watched seat answers by the same route as the bot inside it: the client's bot answers
/// "as this enters" choices through <see cref="IEntryDecisionAgent"/>, so the gate's must too.</summary>
public sealed class WatchedSeatTests
{
    [Fact]
    public async Task AWatchedBot_TakesTheEntryDecision()
    {
        using var game = new TestGame();
        var seat = new InvariantMonitor().Watch(BotSeat.Create(game.Alice, "Default", 1), game.Alice);

        seat.Should().BeAssignableTo<IEntryDecisionAgent>();
        // Only the bot's entry policy answers a question with this marker; the prompt methods do not.
        var question = DeclarativeChoice.Of(game.Alice, null,
            new ChoiceRequest(ChoiceKind.PickOne, "Choose.", Min: 1, Max: 1, ["a", "b"]));
        using var scope = game.Game.EnterScope();
        var act = async () => await ((IEntryDecisionAgent)seat).DecideEntryAsync(question, default);

        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("*[bot-no-policy]*");
    }

    [Fact]
    public void AWrapperThatDropsARole_IsRefused()
    {
        using var game = new TestGame();
        var bot = new BotPlayerAgent(game.Alice, new BotConfig("Default"));

        var act = () => SeatProxies.RequireEveryRole(bot, new ScriptedAgent());

        act.Should().Throw<NotSupportedException>().WithMessage("*drops IEntryDecisionAgent*");
    }
}
