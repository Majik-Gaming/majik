using FluentAssertions;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests;

/// <summary>A bot keeps its counterspell for a spell it can counter: what protects one is on the board for every seat
/// (CR 101.2, 604.1), so the bot uses nothing hidden.</summary>
[Trait("NotAGuard", "plays its own games")]
public sealed class BotsAndSpellsThatCannotBeCounteredTests
{
    [Theory]
    // what protects, the spell cast, its cost, whether the bot counters it
    [InlineData(null, "Grizzly Bears", "1G", true)]
    [InlineData(null, "Terra Stomper", "3GGG", false)]
    [InlineData("Gaea's Herald", "Grizzly Bears", "1G", false)]
    public async Task ABot_DoesNotSpendACounterspellOnAProtectedSpell(string? source, string name, string mana, bool counters)
    {
        var seat = new TestSeat(Deck: ["Forest", "Forest", "Forest", "Forest"]);
        using var game = new TestGame(seat, seat);
        if (source is not null) game.Place(game.Alice, source);
        var spell = game.Place(game.Alice, name, ZoneType.Hand);
        var counter = game.Place(game.Bob, "Counterspell", ZoneType.Hand);
        game.Place(game.Bob, "Island");
        game.Place(game.Bob, "Island");
        game.SetTurn(game.Alice, StepStateType.PreCombatMain, turn: 3);
        game.SetAgent(game.Bob, BotSeat.Create(game.Bob, "Default", 1, "heuristic"));
        game.AddMana(game.Alice, mana);
        (await game.ActAsync(game.Alice, new PriorityAction.CastSpell(spell, []))).Should().BeTrue();

        await game.ResolveAsync();

        counter.Zone.Should().Be(counters ? ZoneType.Graveyard : ZoneType.Hand);
        spell.Zone.Should().Be(counters ? ZoneType.Graveyard : ZoneType.Battlefield);
    }
}
