using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>A spell of several instructions that takes a card from outside the game or costs half a life: what each does
/// is worked out from the printed words (CR 608.2c), with every seat keeping cards outside the game.</summary>
internal static class WishStepsInAGameTests
{
    private const string Half = "lose half your life, rounded up";

    internal static bool Plays(string text) =>
        text.Contains("outside the game", StringComparison.Ordinal) || text.Contains(Half, StringComparison.Ordinal);

    internal static async Task Play(string name, int seats)
    {
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var text = row.OracleText!;
        TestSeat Seat(int life = 20) => new(Life: life, Deck: [.. Enumerable.Repeat("Swamp", 8)]);
        // CR 107.1a: half of 17 is 9, rounded up.
        using var game = new TestGame(alice: Seat(17), bob: Seat(),
            carol: seats > 2 ? Seat() : null, dave: seats > 3 ? Seat() : null);
        var takes = text.Contains("outside the game", StringComparison.Ordinal);
        var (eligible, other) = TakeFromOutsideTheGameSpellGame.CardsFor(text);
        var outside = takes
            ? game.Players.Select(seat => (Seat: seat, Card: game.Place(seat, eligible, ZoneType.Sideboard),
                Left: other is null ? null : game.Place(seat, other, ZoneType.Sideboard))).ToArray()
            : [];
        var spell = game.Place(game.Alice, name, ZoneType.Hand);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, SpellLines.Mana(row.ManaCost));
        (await game.CastAsync(game.Alice, spell)).Should().BeTrue($"{name} is cast");

        await game.ResolveAsync();

        var draws = text.StartsWith("Draw four cards.", StringComparison.Ordinal) ? 4 : 0;
        game.Alice.Zones.Hand.GetCards().Should().HaveCount(draws + (takes ? 1 : 0));
        game.Alice.LifeTotal.Should().Be(text.Contains(Half, StringComparison.Ordinal) ? 8 : 17);
        spell.Zone.Should().Be(text.Contains($"Exile {name}.", StringComparison.Ordinal) ? ZoneType.Exile : ZoneType.Graveyard);
        foreach (var (seat, card, left) in outside)
        {
            card.Zone.Should().Be(seat == game.Alice ? ZoneType.Hand : ZoneType.Sideboard, $"{seat.Name}'s {card.Name}");
            left?.Zone.Should().Be(ZoneType.Sideboard);
        }
        foreach (var seat in game.Players.Skip(1)) seat.LifeTotal.Should().Be(20);
    }
}
