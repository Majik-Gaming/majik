using FluentAssertions;
using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Bot.Tests;

/// <summary>Whole seeded games of both bots with decks full of cards that prevent damage for the rest of the turn:
/// they go on, and the output says when each card was used and what it was used for.</summary>
public sealed class BotTurnDamageShieldGamesTests(ITestOutputHelper output)
{
    private static readonly string[] White =
    [
        "Ethereal Haze", "Pay No Heed", "Safe Passage", "Soul Parry", "Redeem", "Luminesce", "Trained Pronghorn", "Auriok Replica",
        "Burrenton Forge-Tender", "Resistance Fighter", "Songstitcher", "Favored Hoplite", "Pack Leader", "Azorius Ploy", "Safeguard",
    ];

    private static readonly string[] Green =
    [
        "Serene Sunset", "Vine Snare", "Hindervines", "Snag", "Tanglesap", "Hunter's Ambush", "Haze Frog", "Endure", "Thwart the Enemy",
        "Moonlight Geist", "Soratami Cloud Chariot", "Scarecrow", "Al-abara's Carpet", "Stonewise Fortifier", "Eerie Interference",
    ];

    [Theory]
    [InlineData(2, 1, true)]
    [InlineData(2, 2, true)]
    [InlineData(2, 1, false)]
    [InlineData(4, 1, true)]
    [InlineData(4, 2, true)]
    [InlineData(4, 1, false)]
    public async Task ASeededGameGoesOn(int seats, int seed, bool client)
    {
        var order = new Random(seed);
        TestSeat Seat(string[] shields)
        {
            var deck = Enumerable.Repeat("Plains", 12).Concat(Enumerable.Repeat("Forest", 10)).Concat(Enumerable.Repeat("Island", 2))
                .Concat(Enumerable.Repeat("Watchwolf", 4)).Concat(Enumerable.Repeat("Grizzly Bears", 2))
                .Concat(shields.SelectMany(card => Enumerable.Repeat(card, 2))).ToArray();
            order.Shuffle(deck);
            return new TestSeat(Deck: deck);
        }

        using var game = new TestGame(Seat(White), Seat(Green), seats > 2 ? Seat(White) : null, seed: seed,
            dave: seats > 3 ? Seat(Green) : null);
        foreach (var player in game.Players)
            game.SetAgent(player, client ? new BotPlayerAgent(player, new BotConfig("Default"))
                : new Majik.Core.Players.Agents.HeuristicBotAgent());
        var used = new List<string>();
        void Note(string name, Player by)
        {
            if (!White.Contains(name) && !Green.Contains(name)) return;
            var now = game.Context(by);
            var fight = now.Combat is { } combat ? string.Join(",", combat.AttackingOrBlocking().Select(card => $"{card.Name}/{card.Controller!.Name}")) : "";
            var stack = string.Join(",", now.Stack.TargetableOnStack().Select(entry => Majik.Core.Stack.StackEntry.Unwrap(entry) is Majik.Core.Spells.ISpell spell ? spell.Card.Name : "an ability"));
            used.Add($"\n  {now.TurnNumber} {now.CurrentPhase} {by.Name}{(ReferenceEquals(now.ActivePlayer, by) ? "*" : "")} {name} "
                + $"life {by.LifeTotal} fight [{fight}] stack [{stack}]");
        }

        game.Services.EventBus.Subscribe<SpellCastEvent>(e => Note(e.Spell.Card.Name, e.Spell.Controller));
        game.Services.EventBus.Subscribe<AbilityActivatedEvent>(e =>
        {
            if (e.Ability is ActivatedAbility { Source: Majik.Core.Cards.ICard { Controller: { } by } card }) Note(card.Name, by);
        });

        var result = await game.PlayFromStartAsync(turns: 10 * seats).WaitAsync(HangGuard.Bound);

        output.WriteLine($"seats={seats} seed={seed} client={client} {result}: {string.Join("", used)}");
        used.Should().NotBeEmpty("the bots use these cards");
    }
}
