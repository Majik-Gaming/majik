using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Events;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.GeneratedDefinitions;

public sealed class NamedExileSearchInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheStoneBrain_TheControllerCanSearchEvenWhenTheNameDoesNotMatch(int seats)
    {
        using var minimum = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var brain = game.Place(game.Alice, "The Stone Brain");
        var hidden = game.Place(game.Bob, "Island", ZoneType.Library);
        game.Place(game.Bob, "Lightning Bolt", ZoneType.Hand);
        var reveals = game.Record<CardRevealedEvent>();
        var shuffles = game.Record<LibraryShuffledEvent>();
        var draws = game.Record<CardDrawnEvent>();
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "CC");
        game.Script(game.Alice).QueueCardName("Grizzly Bears");
        game.Script(game.Alice).QueueLibraryPick(_ => null);

        (await game.ActivateAsync(game.Alice, brain.Abilities.OfType<ActivatedAbility>().Single(), game.Bob)).Should().BeTrue();
        await game.ResolveAsync();

        brain.Zone.Should().Be(ZoneType.Exile);
        game.Script(game.Alice).LibraryPicksSeen.Should().ContainSingle().Which.Candidates.Should().BeEmpty();
        game.Script(game.Bob).LibraryPicksSeen.Should().BeEmpty();
        reveals.Should().NotContain(e => e.Viewers == null && e.Card == hidden);
        hidden.Zone.Should().Be(ZoneType.Library);
        shuffles.Should().ContainSingle().Which.Player.Should().BeSameAs(game.Bob);
        draws.Should().BeEmpty();
    }
}
