using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests;

/// <summary>CR 115.1a, 101.2 — a bot holding a defined counterspell counters another player's spell, and keeps the card
/// for one that can't be countered or for its own.</summary>
[Trait("NotAGuard", "plays its own games")]
public sealed class BotsAndCounterSpellRowTests
{
    private static TestGame Table(out Card counter, string card)
    {
        var seat = new TestSeat(Deck: ["Island", "Island", "Island", "Island"]);
        var game = new TestGame(seat, seat);
        for (var i = 0; i < 4; i++) game.Place(game.Alice, "Island");
        counter = (Card)game.Place(game.Alice, card, ZoneType.Hand);
        return game;
    }

    [Theory]
    [InlineData("Mystic Denial", "Grizzly Bears", ZoneType.Graveyard)]
    [InlineData("Launch Mishap", "Grizzly Bears", ZoneType.Graveyard)]
    [InlineData("Mystic Denial", "Carnage Tyrant", ZoneType.Battlefield)]
    [InlineData("Counterspell", "Carnage Tyrant", ZoneType.Battlefield)]
    [InlineData("Dissipate", "Grizzly Bears", ZoneType.Exile)]
    [InlineData("Dissipate", "Carnage Tyrant", ZoneType.Battlefield)]
    public async Task ABot_CountersAnOpponentsSpellThatCanBeCountered(string card, string theirs, ZoneType ends)
    {
        using var game = Table(out var counter, card);
        game.SetTurn(game.Bob, StepStateType.PreCombatMain, turn: 3);
        var creature = game.Place(game.Bob, theirs, ZoneType.Hand);
        game.AddMana(game.Bob, "4GG");
        game.SetAgent(game.Alice, BotSeat.Create(game.Alice, "Default", 1, "heuristic"));
        (await game.CastAsync(game.Bob, creature)).Should().BeTrue();

        await game.ResolveAsync();

        creature.Zone.Should().Be(ends);
        counter.Zone.Should().Be(ends is ZoneType.Graveyard or ZoneType.Exile ? ZoneType.Graveyard : ZoneType.Hand);
    }

    // CR 107.3a, 202.3: the X that names a spell there is; a kicker only where the spell needs it; the mode that names it.
    [Theory]
    [InlineData("Spell Blast", "Grizzly Bears", ZoneType.Graveyard)]
    [InlineData("Spell Blast", "Craw Wurm", ZoneType.Battlefield)]
    [InlineData("Highly Illogical", "Grizzly Bears", ZoneType.Graveyard)]
    [InlineData("Highly Illogical", "Craw Wurm", ZoneType.Graveyard)]
    [InlineData("Change the Equation", "Craw Wurm", ZoneType.Graveyard)]
    [InlineData("Gainsay", "Grizzly Bears", ZoneType.Battlefield)]
    public Task ABot_NamesASpellItsCounterspellCan(string card, string theirs, ZoneType ends) =>
        ABot_CountersAnOpponentsSpellThatCanBeCountered(card, theirs, ends);

    [Theory]
    [InlineData("Mystic Denial")]
    [InlineData("Launch Mishap")]
    [InlineData("Counterspell")]
    [InlineData("Dissipate")]
    public async Task ABot_DoesNotCounterItsOwnSpell(string card)
    {
        using var game = Table(out var counter, card);
        var bears = game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);
        game.Place(game.Alice, "Forest");
        game.Place(game.Alice, "Forest");
        game.SetTurn(game.Alice, StepStateType.PreCombatMain, turn: 3);
        foreach (var player in game.Players) game.SetAgent(player, BotSeat.Create(player, "Default", 1, "heuristic"));

        await game.ResolveAsync();

        counter.Zone.Should().Be(ZoneType.Hand);
        bears.Zone.Should().NotBe(ZoneType.Graveyard);
    }
}
