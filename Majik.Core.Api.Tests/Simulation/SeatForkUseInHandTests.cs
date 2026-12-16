using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Simulation;

/// <summary>
/// CR 400.2, 402.3, 406.3, 708.5 — every card of the pool, hidden and offered. What building a card puts in the game,
/// and what the engine works out about it while its owner is asked, is in no field of another seat's fork.
/// </summary>
[Trait("Category", "Guard")]
public sealed class SeatForkUseInHandTests
{
    private const int Parts = 4;
    private const int Together = 12;

    public enum Hidden { Hand, Library, Exile, Manifested }

    /// <summary>How long a card was in a hand before it left it, and how often its owner was offered it there, is not
    /// known.</summary>
    [Theory]
    [InlineData(0, null)]
    [InlineData(1, null)]
    [InlineData(2, null)]
    [InlineData(3, null)]
    [InlineData(0, ZoneType.Graveyard)]
    [InlineData(1, ZoneType.Graveyard)]
    [InlineData(2, ZoneType.Graveyard)]
    [InlineData(3, ZoneType.Graveyard)]
    public Task WhatWasOfferedFromAHandIsNotInTheFork(int part, ZoneType? to) =>
        CompareAsync(part, cards => OfferedAsync(cards, offered: false, to), cards => OfferedAsync(cards, offered: true, to));

    /// <summary>In what order the game built the cards, which is the order of their owner's deck list, is not known:
    /// only the order in which they were seen is.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public Task TheOrderInWhichCardsWereBuiltIsNotInTheFork(int part) =>
        CompareAsync(part, cards => Task.FromResult(Build(cards, backwards: false)), cards => Task.FromResult(Build(cards, backwards: true)));

    /// <summary>Which card a player drew, with each card of the pool in play to see it drawn: the first of a draw step
    /// and one more.</summary>
    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 0)]
    [InlineData(2, 0)]
    [InlineData(3, 0)]
    [InlineData(0, 1)]
    [InlineData(1, 1)]
    [InlineData(2, 1)]
    [InlineData(3, 1)]
    public Task WhichCardWasDrawnIsNotInTheFork(int part, int controller) =>
        CompareAsync(part, cards => Task.FromResult(Draw(cards, controller, "Forest", "Island")), cards => Task.FromResult(Draw(cards, controller, "Orcish Bowmasters", "Leyline of the Void")));

    /// <summary>Which card it is that the seat cannot see.</summary>
    [Theory]
    [InlineData(0, Hidden.Hand)]
    [InlineData(1, Hidden.Hand)]
    [InlineData(2, Hidden.Hand)]
    [InlineData(3, Hidden.Hand)]
    [InlineData(0, Hidden.Library)]
    [InlineData(1, Hidden.Library)]
    [InlineData(2, Hidden.Library)]
    [InlineData(3, Hidden.Library)]
    [InlineData(0, Hidden.Exile)]
    [InlineData(1, Hidden.Exile)]
    [InlineData(2, Hidden.Exile)]
    [InlineData(3, Hidden.Exile)]
    [InlineData(0, Hidden.Manifested)]
    [InlineData(1, Hidden.Manifested)]
    [InlineData(2, Hidden.Manifested)]
    [InlineData(3, Hidden.Manifested)]
    public Task WhichCardIsHiddenIsNotInTheFork(int part, Hidden where) =>
        CompareAsync(part, cards => Task.FromResult(Hide([.. cards.Select(_ => "Forest")], where)), cards => Task.FromResult(Hide(cards, where)));

    private static async Task CompareAsync(int part, Func<string[], Task<string>> one, Func<string[], Task<string>> other)
    {
        // A reversible row ("Island // Island") builds a card no copy of a game can hold (Majik-Gaming/majik#4469).
        var names = EmbeddedCardRepository.Shared.Search(null, implementedOnly: true, limit: int.MaxValue)
            .Where(card => card.IsImplemented).Select(card => card.Name).Distinct(StringComparer.Ordinal)
            .Where(name => name.Split(" // ") is not [var front, var back] || front != back)
            .Order(StringComparer.Ordinal).Where((_, i) => i % Parts == part).ToArray();
        Assert.NotEmpty(names);
        var leaks = new List<string>();
        foreach (var chunk in names.Chunk(Together)) await CompareTheseAsync(chunk);
        Assert.True(leaks.Count == 0, $"{leaks.Count} cards leave a trace in the fork of a seat that cannot see them:\n{string.Join("\n", leaks)}");

        // Several cards at once, and one at a time only to say which it is.
        async Task CompareTheseAsync(string[] cards)
        {
            var difference = SeatForkReadout.Difference(await one(cards), await other(cards));
            if (difference.Length == 0) return;
            var leaked = leaks.Count;
            if (cards.Length > 1)
                foreach (var card in cards) await CompareTheseAsync([card]);
            if (leaks.Count == leaked) leaks.Add($"{string.Join(", ", cards)}: {difference}");
        }
    }

    private static string Build(string[] cards, bool backwards)
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(7));
        using var game = new TestGame(bob: new(Deck: backwards ? [.. cards.Reverse()] : cards));
        var built = game.Bob.Zones.Library.CardsView.ToArray();
        if (backwards) Array.Reverse(built);
        ((Zone)game.Bob.Zones.Library).HoldAgain(built);
        using var scope = game.Game.EnterScope();
        foreach (var card in built)
            game.Services.Zones.MoveCard(card, ZoneType.Library, card is Permanent ? ZoneType.Battlefield : ZoneType.Graveyard, game.Bob);
        return Read(game);
    }

    private static string Draw(string[] cards, int controller, params string[] drawn)
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(7));
        using var game = new TestGame(bob: new(Deck: [.. drawn, "Swamp"]));
        foreach (var name in cards)
        {
            var card = game.Game.CreateCard(game.Players[controller], name);
            if (card is Permanent) game.Place(game.Players[controller], card);
        }
        game.SetTurn(game.Bob, StepStateType.Draw, turn: 2);
        using var scope = game.Game.EnterScope();
        game.Services.EventBus.Publish(new StepStartedEvent(StepStateType.Draw, game.Bob));
        foreach (var _ in drawn) Fx.DrawCards(game.Bob, 1);
        // Some of them let a player draw only one card each turn.
        Assert.InRange(game.Bob.Zones.Hand.CardsView.Count, 1, 2);
        return Read(game);
    }

    private static string Hide(string[] cards, Hidden where)
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(7));
        using var game = new TestGame(bob: where is Hidden.Library or Hidden.Manifested ? new(Deck: [.. cards, "Swamp"]) : null);
        foreach (var name in cards)
        {
            using var scope = game.Game.EnterScope();
            if (where == Hidden.Hand) game.Place(game.Bob, name, ZoneType.Hand);
            if (where == Hidden.Exile) 
                game.Services.Zones.ExileFaceDown(game.Place(game.Bob, name, ZoneType.Library), ZoneType.Library, [game.Bob], game.Bob);
            if (where == Hidden.Manifested) Assert.NotNull(ManifestEffect.Resolve(game.Bob, game.Services.Zones));
        }
        return Read(game);
    }

    private static async Task<string> OfferedAsync(string[] names, bool offered, ZoneType? to)
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(7));
        using var game = new TestGame();
        game.SetTurn(game.Bob);
        var cards = names.Select(name => game.Place(game.Bob, name, ZoneType.Hand)).ToArray();
        game.AddMana(game.Bob, "WWUUBBRRGGCC");
        using var scope = game.Game.EnterScope();
        if (offered)
        {
            PriorityLegalActions.Build(game.Context(game.Bob), game.Services.Effects);
            _ = await new HeuristicBotAgent().ChoosePriorityActionAsync(game.Context(game.Bob));
        }
        foreach (var card in cards)
            game.Services.Zones.MoveCard(card, ZoneType.Hand, to ?? (card is Permanent ? ZoneType.Battlefield : ZoneType.Graveyard), game.Bob);
        return Read(game);
    }

    private static string Read(TestGame game)
    {
        var text = SeatForkReadout.OfAFork(game, viewer: 0, _ => "Elvish Mystic", out var refusal);
        Assert.Equal(SeatForkRefusal.None, refusal);
        return text;
    }
}
