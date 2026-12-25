using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests;

/// <summary>Project item 352461831: both bots use up a Mazemind Tome in whole turns. The fourth page counter, paid as a
/// cost, exiles it for 4 life (CR 603.8).</summary>
public sealed class BotMazemindTomeTests
{
    [Theory]
    [InlineData(2, true)]
    [InlineData(4, true)]
    [InlineData(2, false)]
    [InlineData(4, false)]
    public async Task ABotUsesTheTomeUntilItIsExiled(int seats, bool client)
    {
        TestSeat Seat() => new(Deck: [.. Enumerable.Repeat("Island", 40)]);
        using var game = new TestGame(Seat(), Seat(), seats > 2 ? Seat() : null, dave: seats > 3 ? Seat() : null);
        var tome = (Permanent)game.Place(game.Alice, "Mazemind Tome");
        for (var i = 0; i < 3; i++) game.Place(game.Alice, "Island");
        game.SetAgent(game.Alice, client ? new BotPlayerAgent(game.Alice, new BotConfig("Default")) : new HeuristicBotAgent());
        var used = 0;
        game.Services.EventBus.Subscribe<AbilityActivatedEvent>(e =>
        {
            if (ReferenceEquals(e.Ability.Source, tome)) used++;
        });

        for (var turn = 1; turn <= 6 && tome.Zone == ZoneType.Battlefield; turn++)
            await game.RunTurnAsync(game.Alice, turn * 2 - 1).WaitAsync(HangGuard.Bound);

        used.Should().Be(4);
        tome.Zone.Should().Be(ZoneType.Exile);
        game.Alice.LifeTotal.Should().Be(24);
    }
}
