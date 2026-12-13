using FluentAssertions;
using Majik.Core.Game;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Simulation;

/// <summary>
/// #4729 — a simulated copy keeps one turn tally: the live game's, copied into
/// the copy's own <see cref="GameServices.TurnState"/>, which its driver and
/// its cards' remapped behaviour read.
/// </summary>
public sealed class CopyTurnStateTests
{
    [Fact]
    public async Task Copy_WithLiveTally_HoldsItInItsOwnTurnStateService()
    {
        using var game = new TestGame();
        var lions = game.Place(game.Bob, "Savannah Lions");
        var bears = game.Place(game.Bob, "Grizzly Bears");
        var bolt = game.Place(game.Alice, "Lightning Bolt", ZoneType.Hand);
        var unsummon = game.Place(game.Alice, "Unsummon", ZoneType.Hand);
        game.AddMana(game.Alice, "RU");

        (await game.CastAsync(game.Alice, bolt, lions)).Should().BeTrue();
        await game.ResolveAsync();
        (await game.CastAsync(game.Alice, unsummon, bears)).Should().BeTrue();
        await game.ResolveAsync();

        var (copy, state) = GameBuilder.BuildCopy(game.Players, liveTurnState: game.Services.TurnState);

        state.TurnState.Should().BeSameAs(copy.Services.TurnState);
        copy.Services.TurnState.Should().NotBeSameAs(game.Services.TurnState);
        var bob = copy.Players.Single(player => player.Name == game.Bob.Name);
        copy.Services.TurnState.CreaturesDiedThisTurn.Should().Be(1);
        copy.Services.TurnState.CreaturesDiedByController(bob).Should().Be(1);
        copy.Services.TurnState.CreaturesLeftByController(bob).Should().Be(2);
    }

    [Fact]
    public void Copy_WithoutLiveTally_StillHasATurnStateService()
    {
        using var game = new TestGame();

        var (copy, state) = GameBuilder.BuildCopy(game.Players);

        state.TurnState.Should().BeNull();
        copy.Services.TurnState.Should().NotBeNull();
        copy.Services.TurnState.Should().NotBeSameAs(game.Services.TurnState);
    }
}
