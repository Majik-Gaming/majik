using FluentAssertions;
using Majik.Core.Events;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.GeneratedDefinitions;

public sealed class RevealedHandChoiceInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task Thoughtseize_RevealsAHandOfLandsAndCostsTwoLife(int seats)
    {
        using var minimum = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var spell = game.Place(game.Alice, "Thoughtseize", ZoneType.Hand);
        var land = game.Place(game.Bob, "Island", ZoneType.Hand);
        var reveals = game.Record<CardRevealedEvent>();
        var discards = game.Record<DiscardedEvent>();
        var before = game.Alice.LifeTotal;
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "B");

        (await game.CastAsync(game.Alice, spell, game.Bob)).Should().BeTrue();
        await game.ResolveAsync();

        reveals.Should().ContainSingle().Which.Should().Match<CardRevealedEvent>(e =>
            e.Card == land && e.From == ZoneType.Hand && e.Viewers == null);
        discards.Should().BeEmpty();
        land.Zone.Should().Be(ZoneType.Hand);
        game.Alice.LifeTotal.Should().Be(before - 2);
    }
}
