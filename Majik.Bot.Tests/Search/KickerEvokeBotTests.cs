using System.Collections.Concurrent;
using FluentAssertions;
using Majik.Core.Api;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Random;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Bot.Tests.Search;

/// <summary>
/// The built-in bot (<see cref="BotPlayerAgent"/>) casts spells kicked
/// (CR 702.33) and creatures for their evoke cost (CR 702.74) in a real game,
/// with deck-built cards.
/// </summary>
public sealed class KickerEvokeBotTests
{
    private static readonly EmbeddedCardRepository Repo = new();

    private static List<ICard> Deck(params (string Name, int Count)[] cards) =>
        cards.SelectMany(c => Enumerable.Range(0, c.Count)
                .Select(_ => DeckCardShellBuilder.Build(Repo.GetByName(c.Name)
                    ?? throw new InvalidOperationException($"no card named {c.Name}"))))
            .ToList();

    private static GameFacade Game(List<ICard> alice, List<ICard> bob)
    {
        var facade = GameFacade.Create("Alice", "Bob", alice, bob, cardRepo: Repo);
        facade.ReplaceAliceAgent(new BotPlayerAgent(
            facade.Alice, new BotConfig("AzoriusControl", Strategy: "heuristic", RandomSeed: 1)));
        facade.ReplaceBobAgent(new BotPlayerAgent(
            facade.Bob, new BotConfig("Default", Strategy: "heuristic", RandomSeed: 2)));
        return facade;
    }

    [Fact]
    public async Task Bot_CastsOrimsChantKicked_WhenItCanPayTheKicker()
    {
        var facade = Game(
            Deck(("Plains", 20), ("Orim's Chant", 20)),
            Deck(("Forest", 20), ("Grizzly Bears", 20)));
        var casts = new List<(string Name, bool Kicked)>();
        facade.EventBus.Subscribe<SpellCastEvent>(e =>
        {
            if (ReferenceEquals(e.Spell.Controller, facade.Alice))
                lock (casts) casts.Add((e.Spell.Card.Name, ((Card)e.Spell.Card).WasKicked));
        });

        using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        await facade.StartFullGameAsync(maxTurns: 8, ct: cts.Token, rng: new GameRandom(7));
        await facade.FullGameTask!;

        casts.Should().Contain(c => c.Name == "Orim's Chant" && c.Kicked,
            "with two Plains the bot pays the kicker {W} with the mana cost {W} (CR 601.2f)");
    }

    [Fact]
    public async Task Bot_CastsAKickedCreature_OnceItCanPayTheKicker()
    {
        var facade = Game(
            Deck(("Forest", 20), ("Kavu Titan", 20)),
            Deck(("Forest", 20), ("Grizzly Bears", 20)));
        var casts = new List<(int Lands, bool Kicked)>();
        facade.EventBus.Subscribe<SpellCastEvent>(e =>
        {
            if (ReferenceEquals(e.Spell.Controller, facade.Alice) && e.Spell.Card.Name == "Kavu Titan")
                lock (casts)
                    casts.Add((facade.Alice.Zones.Battlefield.GetCards().Count(c => c.Name == "Forest"),
                        ((Card)e.Spell.Card).WasKicked));
        });

        using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        await facade.StartFullGameAsync(maxTurns: 14, ct: cts.Token, rng: new GameRandom(7));
        await facade.FullGameTask!;

        casts.Should().Contain(c => c.Kicked && c.Lands >= 5, "{1}{G} and the kicker {2}{G} are five mana (CR 601.2f)");
        casts.Should().NotContain(c => c.Kicked && c.Lands < 5);
    }

    // CR 702.74a: an evoked creature is sacrificed as it enters, so the bot pays the price only for what its entry does.
    [Theory]
    [InlineData("Forest", "Grizzly Bears", true)]
    // A black creature is no target of Shriekmaw's "nonartifact, nonblack creature" (CR 603.3d).
    [InlineData("Swamp", "Walking Corpse", false)]
    public async Task Bot_EvokesShriekmaw_OnlyWhenItsEntryHasATarget(string land, string theirCreature, bool evokes)
    {
        var facade = Game(
            Deck(("Swamp", 20), ("Shriekmaw", 20)),
            Deck((land, 20), (theirCreature, 20)));
        var evoked = Evoked(facade, "Shriekmaw");

        using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        await facade.StartFullGameAsync(maxTurns: 8, ct: cts.Token, rng: new GameRandom(7));
        await facade.FullGameTask!;

        (evoked.Count > 0).Should().Be(evokes);
    }

    // CR 702.74a, 118.9: the price is a black card from the hand.
    [Fact]
    public async Task Bot_EvokesGrief_ByExilingABlackCard()
    {
        var facade = Game(
            Deck(("Swamp", 14), ("Grief", 26)),
            Deck(("Forest", 20), ("Grizzly Bears", 20)));
        var evoked = Evoked(facade, "Grief");

        using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        await facade.StartFullGameAsync(maxTurns: 8, ct: cts.Token, rng: new GameRandom(7));
        await facade.FullGameTask!;

        evoked.Should().NotBeEmpty("the opponent holds cards that Grief can take");
        facade.Alice.Zones.Exile.GetCards().Should().Contain(c => c.Name == "Grief",
            "a black card was exiled from hand to pay the evoke cost");
    }

    private static ConcurrentBag<ICard> Evoked(GameFacade facade, string name)
    {
        var evoked = new ConcurrentBag<ICard>();
        facade.EventBus.Subscribe<CardMovedEvent>(e =>
        {
            if (e.Card is Creature { PricePaid: AlternativePriceKeyword.Evoke } creature && creature.Name == name
                && e.ToZone == ZoneType.Battlefield)
                evoked.Add(creature);
        });
        return evoked;
    }
}
