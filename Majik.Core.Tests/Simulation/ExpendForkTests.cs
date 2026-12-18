using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Simulation;

/// <summary>
/// #5665 step 2 — the mana a player has spent on spells this turn (CR 700.14) is in the copy of a game the bot searches, so
/// "whenever you expend N" is judged there as in the real game: a copy taken between two casts crosses on the next one, and
/// what the copy does never reaches the real game's tally.
/// </summary>
public sealed class ExpendForkTests
{
    private static Player CopyOf(TestGame game, Player player)
    {
        var (copy, _) = GameBuilder.BuildCopy(game.Players, game.Services.Stack, game.Context().TurnState, game.Services.Cards);
        return copy.Players.Single(p => p.Name == player.Name);
    }

    [Fact]
    public async Task TheTally_IsTheSameInTheCopy_BetweenTwoCasts_AndAfterTheCrossingCast()
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Wandertale Mentor");
        var bears = game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);
        game.AddMana(game.Alice, "1G");
        (await game.CastAsync(game.Alice, bears)).Should().BeTrue();
        await game.ResolveAsync();
        CopyOf(game, game.Alice).ManaSpentOnSpellsThisTurn.Should().Be(2, "taken between two casts");

        var giant = game.Place(game.Alice, "Hill Giant", ZoneType.Hand);
        game.AddMana(game.Alice, "3R");
        (await game.CastAsync(game.Alice, giant)).Should().BeTrue();
        await game.ResolveAsync();

        game.Alice.ManaSpentOnSpellsThisTurn.Should().Be(6);
        CopyOf(game, game.Alice).ManaSpentOnSpellsThisTurn.Should().Be(6, "taken after the cast that crossed 4");
        CopyOf(game, game.Bob).ManaSpentOnSpellsThisTurn.Should().Be(0);
    }

    [Fact]
    public async Task TheCopysTally_IsItsOwn_AndTheRealGamesDoesNotChange()
    {
        using var game = new TestGame();
        var bears = game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);
        game.AddMana(game.Alice, "1G");
        (await game.CastAsync(game.Alice, bears)).Should().BeTrue();

        var copied = CopyOf(game, game.Alice);
        copied.ResetTurnTrackers();

        copied.ManaSpentOnSpellsThisTurn.Should().Be(0, "the copy's own turn start resets the copy's tally");
        game.Alice.ManaSpentOnSpellsThisTurn.Should().Be(2, "and the real game's player is not the copy's");
    }
}
