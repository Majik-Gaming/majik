using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests;

public sealed class BotFiremindsResearchTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheBotSpendsTheCountersAfterTheCastMakesTheDrawPayable(int seats)
    {
        TestSeat Seat() => new(Deck: [.. Enumerable.Repeat("Wastes", 24)]);
        using var game = new TestGame(Seat(), Seat(), seats > 2 ? Seat() : null, dave: seats > 3 ? Seat() : null);
        var research = (Permanent)game.Place(game.Alice, "Firemind's Research");
        game.Place(game.Alice, "Island");
        game.Place(game.Alice, "Wastes");
        research.Counters.Add(CounterType.Charge);

        var activations = game.Record<AbilityActivatedEvent>();
        game.SetAgent(game.Alice, new BotPlayerAgent(game.Alice, new BotConfig("Default")));
        await game.RunTurnAsync(game.Bob, 1).WaitAsync(HangGuard.Bound);
        activations.Should().NotContain(activated => activated.Ability.Source == research);

        game.SetTurn(game.Alice, turn: 2);
        game.AddMana(game.Alice, "1W");
        (await game.CastAsync(game.Alice, game.Place(game.Alice, "Revitalize", ZoneType.Hand))).Should().BeTrue();
        await game.ResolveAsync();
        research.Counters.Count(CounterType.Charge).Should().Be(2);

        await game.RunTurnAsync(game.Bob, 3).WaitAsync(HangGuard.Bound);
        activations.Should().ContainSingle(activated => activated.Ability.Source == research);
        research.Counters.Count(CounterType.Charge).Should().Be(0);
    }
}
