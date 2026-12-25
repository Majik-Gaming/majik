using FluentAssertions;
using Majik.Bot;
using Majik.Core.Events;
using Majik.Core.Spells;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Bot.Tests;

/// <summary>Whole seeded games of the client's bot with decks of cards that put cards from the hand onto the battlefield:
/// they finish, and the output says what the bot put in.</summary>
public sealed class BotHandEntryGamesTests(ITestOutputHelper output)
{
    private static readonly string[] Cards =
    [
        "Growth Spiral", "Eureka Moment", "Sakura-Tribe Scout", "Llanowar Scout", "Skyshroud Ranger", "Arboreal Grazer",
        "Elvish Pioneer", "Walking Atlas", "Quicksilver Amulet", "Dragon Arch", "Elvish Piper", "Chulane, Teller of Tales",
    ];

    private static object? Value(object? of, string property) => of?.GetType()
        .GetProperties(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic)
        .FirstOrDefault(p => p.Name == property || p.Name.EndsWith("." + property, StringComparison.Ordinal))?.GetValue(of);

    [Theory]
    [InlineData(2, 1)]
    [InlineData(2, 2)]
    [InlineData(2, 3)]
    [InlineData(4, 1)]
    [InlineData(4, 2)]
    [InlineData(4, 3)]
    public async Task ASeededGame_Finishes(int seats, int seed)
    {
        var order = new Random(seed);
        TestSeat Seat()
        {
            var deck = Enumerable.Repeat("Forest", 17).Concat(Enumerable.Repeat("Island", 9))
                .Concat(Enumerable.Repeat("Grizzly Bears", 6)).Concat(Enumerable.Repeat("Watchwolf", 4))
                .Concat(Cards.SelectMany(card => Enumerable.Repeat(card, 2))).ToArray();
            order.Shuffle(deck);
            return new TestSeat(Deck: deck);
        }

        using var game = new TestGame(Seat(), Seat(), seats > 2 ? Seat() : null, seed: seed, dave: seats > 3 ? Seat() : null);
        foreach (var player in game.Players) game.SetAgent(player, new BotPlayerAgent(player, new BotConfig("Default")));
        var put = new List<string>();
        game.Services.EventBus.Subscribe<CardMovedEvent>(e =>
        {
            if (e.FromZone != ZoneType.Hand || e.ToZone != ZoneType.Battlefield) return;
            var resolving = game.Services.Stack.CurrentlyResolving;
            var by = resolving switch
            {
                null => null,
                Spell spell => ReferenceEquals(spell.Card, e.Card) ? null : spell.Card.Name,
                // An activation and a triggered ability both hold their ability, whose source is named.
                _ => (Value(Value(resolving, "Ability"), "Source") as Core.Cards.ICard)?.Name ?? resolving.GetType().Name,
            };
            if (by is not null) put.Add($"{e.Card.Owner!.Name} {by} -> {e.Card.Name}");
        });

        var result = await game.PlayFromStartAsync(turns: 40 * seats).WaitAsync(HangGuard.Bound);

        output.WriteLine($"seats={seats} seed={seed} winner={result.Winner?.Name ?? "none"} "
            + $"reason={result} puts={put.Count}: " + string.Join("; ", put.GroupBy(p => p[(p.IndexOf(' ') + 1)..])
                .Select(g => $"{g.Key} x{g.Count()}")));
        put.Should().NotBeEmpty("the bot uses these cards");
    }
}
