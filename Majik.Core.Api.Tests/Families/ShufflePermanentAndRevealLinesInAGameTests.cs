using FluentAssertions;
using Majik.Core.Api.Tests.Catalog;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Random;
using Majik.Core.Rules;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[CatalogOwner(typeof(ShufflePermanentAndRevealFamily))]
[PlaysFamily(ShufflePermanentAndRevealFamily.FamilyName)]
public sealed class ShufflePermanentAndRevealLinesInAGameTests
{
    private const string Warp = "Chaos Warp";
    private const string BobCommander = "Isamaru, Hound of Konda";
    private const string AliceCommander = "Lathliss, Dragon Queen";
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>(StringComparer.Ordinal);
    private static WholeLineFamily Family => FamilyRegistry.LineFamily(ShufflePermanentAndRevealFamily.FamilyName);

    public static TheoryData<string, bool, bool> Cards()
    {
        var data = new TheoryData<string, bool, bool>();
        foreach (var card in Family.PlayedCards())
            foreach (var fourSeats in new[] { false, true })
                foreach (var permanentOnTop in new[] { false, true })
                    data.Add(card, fourSeats, permanentOnTop);
        return data;
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public async Task TheOwnerShufflesAndOnlyTheTopCardIsRevealed(string name, bool fourSeats, bool permanentOnTop)
    {
        // The shuffled library starts as Forest, Opt, a second land, then the targeted Lotus Petal.
        var seed = SeedForTop(4, permanentOnTop ? 0 : 1);
        using var game = CommanderGame(seed, fourSeats);
        var target = game.Place(game.Bob, "Lotus Petal");
        game.Place(game.Bob, "Forest", ZoneType.Library);
        game.Place(game.Bob, "Opt", ZoneType.Library);
        game.Place(game.Bob, "Island", ZoneType.Library);
        var expected = game.Bob.Zones.Library.GetCards().Append(target).ToList();
        new GameRandom(seed).Shuffle(expected);
        var top = expected[0];
        top.Name.Should().Be(permanentOnTop ? "Forest" : "Opt");
        var cast = SpellLines.InHandWithItsMana(game, EmbeddedCardRepository.Shared.GetByName(name)!);
        (await game.CastAsync(game.Alice, cast, target)).Should().BeTrue();
        ((Permanent)target).ChangeController(fourSeats ? game.Carol : game.Alice);

        var shuffles = game.Record<LibraryShuffledEvent>();
        var reveals = game.Record<CardRevealedEvent>();
        var otherLibraries = game.Players.Where(player => player != game.Bob)
            .ToDictionary(player => player, player => player.Zones.Library.GetCards().ToArray());
        var visibility = new List<(bool WasShuffled, bool TopVisible, bool OtherFacesHidden)>();
        game.Services.EventBus.Subscribe<CardRevealedEvent>(revealed => visibility.Add((
            shuffles.Count == 1,
            game.Players.All(viewer => SeatCardView.Of(viewer, revealed.Card).MayKnowFace),
            game.Bob.Zones.Library.GetCards().Where(card => card != revealed.Card)
                .All(card => game.Players.All(viewer => !SeatCardView.Of(viewer, card).MayKnowFace)))));

        await game.ResolveAsync();

        shuffles.Should().ContainSingle().Which.Player.Should().Be(game.Bob);
        AssertReveal(reveals, game, top);
        visibility.Should().Equal((true, true, true));
        foreach (var (player, library) in otherLibraries)
            player.Zones.Library.GetCards().Should().Equal(library);
        game.Bob.Zones.Library.GetCards().Should().Equal(permanentOnTop ? expected.Skip(1) : expected);
        if (permanentOnTop)
        {
            top.Zone.Should().Be(ZoneType.Battlefield);
            top.Controller.Should().Be(game.Bob);
        }
        else
        {
            top.Zone.Should().Be(ZoneType.Library);
            game.Players.Should().OnlyContain(viewer => !SeatCardView.Of(viewer, top).MayKnowFace);
        }
        target.Zone.Should().Be(ZoneType.Library);
        cast.Zone.Should().Be(ZoneType.Graveyard);
        game.Alice.ManaPool.IsEmpty.Should().BeTrue();
    }

    [Fact]
    public async Task ATargetThatLeftAndReturnedDoesNotCauseAShuffle()
    {
        using var game = CommanderGame(1, fourSeats: false);
        var target = game.Place(game.Bob, "Grizzly Bears");
        var top = game.Place(game.Bob, "Island", ZoneType.Library);
        var reference = target.Ref;
        var cast = await Cast(game, target);
        game.Leave(target, ZoneType.Exile);
        game.Enter(game.Bob, target);
        var shuffles = game.Record<LibraryShuffledEvent>();
        var reveals = game.Record<CardRevealedEvent>();

        await game.ResolveAsync();

        target.Ref.Should().NotBe(reference);
        target.Zone.Should().Be(ZoneType.Battlefield);
        cast.Zone.Should().Be(ZoneType.Graveyard);
        game.Bob.Zones.Library.GetCards().Should().Equal(top);
        shuffles.Should().BeEmpty();
        reveals.Should().BeEmpty();
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public async Task ACommanderReplacementDoesNotSkipTheShuffle(bool returnToCommand, bool hasLibraryCard)
    {
        using var game = CommanderGame(1);
        var commander = game.CommandersOf(game.Bob).Single();
        game.Enter(game.Bob, commander);
        var reference = commander.Ref;
        var forest = hasLibraryCard ? game.Place(game.Bob, "Forest", ZoneType.Library) : null;
        game.Script(game.Bob).QueueYesNo(returnToCommand);
        await Cast(game, commander);
        var shuffles = game.Record<LibraryShuffledEvent>();
        var reveals = game.Record<CardRevealedEvent>();

        await game.ResolveAsync();

        var shuffle = shuffles.Should().ContainSingle().Which;
        shuffle.Player.Should().Be(game.Bob);
        shuffle.CardCount.Should().Be(returnToCommand && forest is null ? 0 : 1);
        commander.Zone.Should().Be(returnToCommand ? ZoneType.Command : ZoneType.Battlefield);
        commander.Ref.Should().NotBe(reference);
        if (forest is not null)
        {
            AssertReveal(reveals, game, forest);
            forest.Zone.Should().Be(ZoneType.Battlefield);
        }
        else if (returnToCommand)
            reveals.Should().BeEmpty();
        else
            AssertReveal(reveals, game, commander);
    }

    [Fact]
    public async Task ATokenInTheFirstShuffledSlotIsNotARevealedCard()
    {
        using var game = CommanderGame(SeedForTop(2, 1));
        var token = game.Place(game.Bob, TokenFactory.CreateTreasure(game.Bob));
        var opt = game.Place(game.Bob, "Opt", ZoneType.Library);
        await Cast(game, token);
        var shuffles = game.Record<LibraryShuffledEvent>();
        var reveals = game.Record<CardRevealedEvent>();

        await game.ResolveAsync();

        shuffles.Should().ContainSingle().Which.Player.Should().Be(game.Bob);
        AssertReveal(reveals, game, opt);
        game.Bob.Zones.Library.GetCards().Should().Equal(opt);
        game.Bob.Zones.Battlefield.GetCards().Should().NotContain(token);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ARevealedAuraUsesItsOwnersAttachmentChoice(bool canAttach)
    {
        using var game = CommanderGame(SeedForTop(2, 0));
        var target = game.Place(game.Bob, "Lotus Petal");
        var aura = (Permanent)game.Place(game.Bob, "Pacifism", ZoneType.Library);
        Permanent? chosen = null;
        if (canAttach)
        {
            game.Place(game.Alice, "Grizzly Bears");
            chosen = (Permanent)game.Place(game.Bob, "Hill Giant");
            game.Script(game.Bob).QueueFromPile(chosen);
        }
        await Cast(game, target);
        var reveals = game.Record<CardRevealedEvent>();

        await game.ResolveAsync();

        AssertReveal(reveals, game, aura);
        aura.Zone.Should().Be(canAttach ? ZoneType.Battlefield : ZoneType.Library);
        aura.AttachedTo.Should().BeSameAs(chosen);
        if (!canAttach) game.Bob.Zones.Library.GetCards().First().Should().BeSameAs(aura);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACommanderDeckCanIncludeChaosWarp(int seats)
    {
        var repo = EmbeddedCardRepository.Shared;
        CardPlayability.RefusedIn([Warp], repo, seats).Should().BeEmpty();
        DeckCheck.Problems([new(AliceCommander, 1, IsCommander: true), new(Warp, 1), new("Mountain", 98)], [],
            GameFormat.Commander, repo, seats).Should().BeEmpty();
        using var game = CommanderGame(SeedForTop(2, 0), seats == 4, playersGame: true);
        var target = game.Place(game.Bob, "Lotus Petal");
        var top = game.Place(game.Bob, "Island", ZoneType.Library);
        var cast = await Cast(game, target);
        cast.Definition.Should().NotBeNull();
        var reveals = game.Record<CardRevealedEvent>();
        await game.ResolveAsync();
        AssertReveal(reveals, game, top);
        cast.Zone.Should().Be(ZoneType.Graveyard);
        target.Zone.Should().Be(ZoneType.Library);
        top.Zone.Should().Be(ZoneType.Battlefield);
    }

    private static TestGame CommanderGame(int seed, bool fourSeats = false, bool playersGame = false) =>
        new(alice: new(Commanders: [AliceCommander]), bob: new(Commanders: [BobCommander]),
            carol: fourSeats ? new(Commanders: ["Tasigur, the Golden Fang"]) : null,
            dave: fourSeats ? new(Commanders: ["Aurelia, the Warleader"]) : null,
            seed: seed, format: GameFormat.Commander, playersGame: playersGame);

    private static async Task<Card> Cast(TestGame game, ICard target)
    {
        var cast = SpellLines.InHandWithItsMana(game, EmbeddedCardRepository.Shared.GetByName(Warp)!);
        (await game.CastAsync(game.Alice, cast, target)).Should().BeTrue();
        return cast;
    }

    private static void AssertReveal(List<CardRevealedEvent> reveals, TestGame game, ICard card)
    {
        var reveal = reveals.Should().ContainSingle().Which;
        reveal.Card.Should().BeSameAs(card);
        reveal.Player.Should().Be(game.Bob);
        reveal.From.Should().Be(ZoneType.Library);
        reveal.Viewers.Should().BeNull("every seat gets a public reveal");
    }

    private static int SeedForTop(int count, int position) =>
        Enumerable.Range(1, 32).First(seed =>
        {
            var order = Enumerable.Range(0, count).ToArray();
            new GameRandom(seed).Shuffle(order);
            return order[0] == position;
        });
}
