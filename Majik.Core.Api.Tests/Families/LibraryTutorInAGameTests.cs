using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Decisions;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Primitives;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
public sealed class LibraryTutorInAGameTests
{
    [Theory]
    [ExpectsRefusedAnswer(typeof(ChooseOne<ICard>))]
    [InlineData(2, 0)]
    [InlineData(2, 1)]
    [InlineData(2, 2)]
    [InlineData(3, 2)]
    [InlineData(4, 2)]
    [InlineData(4, 100)]
    public async Task DemonicTutorFindsOnePrivatelyEvenIfThePlayerTriesToPass(int seats, int librarySize)
    {
        using var game = Table(seats);
        var you = game.Alice;
        for (var index = 0; index < librarySize; index++)
            game.Place(you, index == 0 ? "Forest" : "Opt", ZoneType.Library);
        game.AddMana(you, "BB");
        var spell = game.Place(you, "Demonic Tutor", ZoneType.Hand);
        var offered = 0;
        game.Script(you).QueueLibraryPick(cards =>
        {
            offered = cards.Count;
            return null;
        });
        var reveals = game.Record<CardRevealedEvent>();
        var draws = game.Record<CardDrawnEvent>();
        var shuffles = game.Record<LibraryShuffledEvent>();
        var searches = game.Record<ZonesSearchedEvent>();

        Assert.True(await game.CastAsync(you, spell));
        await game.ResolveAsync();

        Assert.Equal(librarySize, offered);
        Assert.Equal(Math.Min(1, librarySize), you.Zones.Hand.CardsView.Count);
        Assert.Empty(reveals);
        Assert.Empty(draws);
        Assert.Single(shuffles);
        Assert.Single(searches);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task BeholdDiscardsFirstThenTakesAllAvailableCards(int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var discard = game.Place(you, "Mountain", ZoneType.Hand);
        var first = game.Place(you, "Opt", ZoneType.Library);
        var second = game.Place(you, "Forest", ZoneType.Library);
        game.Script(you).QueueLibraryPick(cards =>
        {
            Assert.Equal(ZoneType.Graveyard, discard.Zone);
            return cards.Single(card => card == second);
        });
        game.Script(you).QueueLibraryPick(cards => Assert.Single(cards));
        var reveals = game.Record<CardRevealedEvent>();
        var shuffles = game.Record<LibraryShuffledEvent>();

        game.AddMana(you, "BBBBBBB");
        await Cast(game, game.Place(you, "Behold the Beyond", ZoneType.Hand));

        Assert.Contains(first, you.Zones.Hand.CardsView);
        Assert.Contains(second, you.Zones.Hand.CardsView);
        Assert.Empty(reveals);
        Assert.Single(shuffles);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, true)]
    public async Task ManaValueTwoOnlyOffersMatchingArtifacts(int seats, bool accepts)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var two = game.Place(you, "Arcane Signet", ZoneType.Library);
        game.Place(you, "Sol Ring", ZoneType.Library);
        game.Place(you, "Commander's Sphere", ZoneType.Library);
        game.Place(you, "Grizzly Bears", ZoneType.Library);
        game.Script(you).QueueLibraryPick(cards =>
        {
            Assert.Same(two, Assert.Single(cards));
            return accepts ? two : null;
        });
        var reveals = game.Record<CardRevealedEvent>();
        var shuffles = game.Record<LibraryShuffledEvent>();

        await Cast(game, Fixture(game, Read("Search your library for an artifact card with mana value 2, reveal it, put it into your hand, then shuffle")));

        Assert.Equal(accepts ? ZoneType.Hand : ZoneType.Library, two.Zone);
        Assert.Equal(accepts ? 1 : 0, reveals.Count);
        Assert.Single(shuffles);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LinSivviOffersOnlyRebelPermanentsAtOrBelowTheAnnouncedX(bool chooseKindred)
    {
        using var game = Table(2);
        var you = game.Alice;
        var lin = (Permanent)game.Place(you, "Lin Sivvi, Defiant Hero");
        var kindred = Place(CardDefinition.Enchantment("Fixture Rebel Enchantment", "{3}")
            .WithType(CardType.Kindred).WithSubtype(CardSubtype.Rebel));
        var creature = game.Place(you, "Defiant Falcon", ZoneType.Library);
        var aboveX = game.Place(you, "Ramosian Commander", ZoneType.Library);
        var nonpermanent = Place(CardDefinition.Instant("Fixture Rebel Instant", "{1}")
            .WithType(CardType.Kindred).WithSubtype(CardSubtype.Rebel));
        var nonRebel = game.Place(you, "Grizzly Bears", ZoneType.Library);
        var chosen = chooseKindred ? kindred : creature;

        game.AddMana(you, "CCC");
        game.Script(you).QueueX(3);
        game.Script(you).QueueLibraryPick(cards =>
        {
            Assert.Equal(2, cards.Count);
            Assert.Contains(kindred, cards);
            Assert.Contains(creature, cards);
            return chosen;
        });

        var ability = Assert.Single(lin.Abilities.OfType<ActivatedAbility>(),
            ability => ability.Definition is ActivatedAbilityDef { Effect: EffectDef.SearchForLands });
        Assert.True(await game.ActivateAsync(you, ability));
        await game.ResolveAsync();

        Assert.Contains(you.Zones.Battlefield.CardsView, card => card.Name == chosen.Name);
        Assert.All(new[] { aboveX, nonpermanent, nonRebel }, card => Assert.Equal(ZoneType.Library, card.Zone));

        ICard Place(CardDefinitionBuilder builder) =>
            game.Place(you, DefinitionBuild.Build(builder.Build(), you), ZoneType.Library);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, true)]
    public async Task OpenTheArmoryOffersBothAlternativesAndRevealsOnlyTheChosenCard(int seats, bool chooseAura)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var aura = game.Place(you, "Pacifism", ZoneType.Library);
        var equipment = game.Place(you, "Bonesplitter", ZoneType.Library);
        game.Place(you, "Sol Ring", ZoneType.Library);
        game.Place(you, "Grizzly Bears", ZoneType.Library);
        var pick = chooseAura ? aura : equipment;
        game.Script(you).QueueLibraryPick(cards =>
        {
            Assert.Equal(2, cards.Count);
            Assert.Contains(aura, cards);
            Assert.Contains(equipment, cards);
            return pick;
        });
        var reveals = game.Record<CardRevealedEvent>();
        var shuffles = game.Record<LibraryShuffledEvent>();

        game.AddMana(you, "WW");
        await Cast(game, game.Place(you, "Open the Armory", ZoneType.Hand));

        Assert.Same(pick, Assert.Single(you.Zones.Hand.CardsView));
        var revealed = Assert.Single(reveals);
        Assert.Same(pick, revealed.Card);
        Assert.Null(revealed.Viewers);
        Assert.Single(shuffles);
    }

    internal static IReadOnlyList<string> OrderedSearchCards { get; } = ["Congregation at Dawn", "Dwarven Recruiter"];

    public static TheoryData<string, int> OrderedSearches()
    {
        var data = new TheoryData<string, int>();
        foreach (var card in OrderedSearchCards)
        {
            data.Add(card, 2);
            data.Add(card, 4);
        }
        return data;
    }

    [Theory]
    [MemberData(nameof(OrderedSearches))]
    public async Task SearchRevealsThenShufflesBelowTheChosenOrder(string name, int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var isSpell = name == "Congregation at Dawn";
        var first = game.Place(you, isSpell ? "Grizzly Bears" : "Dwarfhold Champion", ZoneType.Library);
        var second = game.Place(you, isSpell ? "Hill Giant" : "Bloodfire Dwarf", ZoneType.Library);
        game.Place(you, "Opt", ZoneType.Library);
        game.Place(you, "Forest", ZoneType.Library);
        game.Script(you).QueueLibraryPick(cards => cards.Single(card => card == first));
        game.Script(you).QueueLibraryPick(cards => Assert.Single(cards));
        game.Script(you).QueueChoice(cards => cards.Reverse().ToArray());
        var reveals = game.Record<CardRevealedEvent>();
        var shuffles = game.Record<LibraryShuffledEvent>();

        if (isSpell)
        {
            game.AddMana(you, "GGW");
            await Cast(game, game.Place(you, name, ZoneType.Hand));
        }
        else
        {
            await game.EnterAsync(you, name);
            await game.ResolveAsync();
        }

        Assert.Equal(new[] { second, first }, you.Zones.Library.CardsView.Take(2));
        foreach (var card in new[] { second, first })
        {
            Assert.True(HiddenZoneReveals.KnowsLibraryOrder(card, you));
            Assert.False(HiddenZoneReveals.KnowsLibraryOrder(card, game.Bob));
        }
        Assert.Equal(new[] { first, second }, reveals.Select(evt => evt.Card));
        Assert.Single(shuffles);
        await Fx.DrawCardsAsync(you, 2, ResolutionContext.For(you, game.Script(you), game.Context(you), null));
        Assert.Equal(new[] { second, first }, you.Zones.Hand.CardsView);
    }

    [Theory]
    [InlineData(2, false, 0)]
    [InlineData(4, true, 0)]
    [InlineData(4, false, 4)]
    public async Task RestrictionsApplyBeforeAnyOfferOrLook(int seats, bool optional, int limit)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var blocker = (Permanent)game.Place(game.Bob, "Hill Giant");
        game.Services.Effects.Register(RuleEffects.LimitLibrarySearch(blocker, limit));
        for (var i = 0; i < 4; i++) game.Place(you, "Opt", ZoneType.Library);
        var fifth = game.Place(you, "Forest", ZoneType.Library);
        var decisions = new DecisionLog();
        decisions.Attach(game.Game);
        var searches = game.Record<ZonesSearchedEvent>();
        var shuffles = game.Record<LibraryShuffledEvent>();
        var search = Read("Search your library for a land card, put it into your hand, then shuffle") with { May = optional };
        var spell = Fixture(game, search);

        await Cast(game, spell);

        var offered = decisions.Entries.Select(entry => entry.Decision).ToArray();
        if (limit == 0) Assert.DoesNotContain(offered.OfType<ChooseOne<ICard>>(),
            choice => choice.Context.Reason == DecisionReason.LibrarySearch);
        else
        {
            var pick = Assert.Single(offered.OfType<ChooseOne<ICard>>(), choice => choice.Context.Reason == DecisionReason.LibrarySearch);
            Assert.Empty(pick.Options);
            Assert.Equal(4, pick.Shown!.Count);
            Assert.DoesNotContain(fifth, pick.Shown);
        }
        Assert.Equal(limit == 0 ? 0 : 1, searches.Count);
        Assert.Equal(optional ? 0 : 1, shuffles.Count);
        Assert.Empty(game.Script(you).YesNoAsked);
    }

    internal static bool ReadsJoined(string line) => JoinedSearch(line) is not null;

    private static string? JoinedSearch(string line) => line.TrimEnd('.').Split(". ", StringSplitOptions.None) switch
    {
        ["Discard your hand", var search] when QualifiedLibrarySearchObserver.Reads(search) => search,
        [var search, "You lose 3 life" or "Draw a card"] when QualifiedLibrarySearchObserver.Reads(search) => search,
        _ => null,
    };

    internal static async Task PlayJoined(CardEntity card, string words, int seats, SpellDef? definition = null)
    {
        var search = new QualifiedLibrarySearchObserver(JoinedSearch(words)!);
        using var game = Table(Math.Max(seats, NodePilot.Table.MinimumSeats));
        NodePilot.Table.Count();
        var you = game.Alice;
        game.AddMana(you, new string('B', 10) + new string('U', 5));
        var spell = definition is null ? game.Place(you, card.Name, ZoneType.Hand) : Fixture(game, definition.Effect);
        var first = words.StartsWith("Discard your hand. ", StringComparison.Ordinal)
            ? game.Place(you, "Forest", ZoneType.Hand) : null;
        var candidates = search.Arrange(game, you, resolutions: 1, queue: false);
        var result = search.Observe(game, you);
        foreach (var witness in candidates)
            game.Script(you).QueueLibraryPick(cards =>
            {
                if (first is not null) Assert.Equal(ZoneType.Graveyard, first.Zone);
                return cards.Single(candidate => candidate == witness);
            });
        if (words.EndsWith("Draw a card.", StringComparison.Ordinal))
            game.Place(you, "Island", ZoneType.Library);
        var steps = new List<string>();
        game.Services.EventBus.Subscribe<LibraryShuffledEvent>(_ => steps.Add("shuffle"));
        game.Services.EventBus.Subscribe<LifeChangedEvent>(evt => steps.Add($"life {evt.NewLife - evt.PreviousLife}"));
        game.Services.EventBus.Subscribe<CardDrawnEvent>(_ => steps.Add("draw"));

        await Cast(game, spell);

        Assert.Equal("search resolved", result(1));
        Assert.Equal(words.EndsWith("Draw a card.", StringComparison.Ordinal) ? ["shuffle", "draw"]
            : words.EndsWith("You lose 3 life.", StringComparison.Ordinal) ? ["shuffle", "life -3"] : new[] { "shuffle" }, steps);
    }

    private static EffectDef.SearchForLands Read(string words) =>
        Assert.IsType<EffectDef.SearchForLands>(LandSearchEffectFamily.ReadLibrary(words));

    private static TestGame Table(int seats)
    {
        var extra = seats >= 3 ? new TestSeat() : null;
        return new TestGame(new TestSeat(), new TestSeat(), extra, dave: seats == 4 ? extra : null, playersGame: true);
    }

    private static ICard Fixture(TestGame game, EffectDef search) =>
        game.Place(game.Alice, DefinitionBuild.Build(CardDefinition.Sorcery("Fixture Tutor", "{0}")
            .Spell(static _ => { }, search).Build(), game.Alice), ZoneType.Hand);

    private static async Task Cast(TestGame game, ICard spell)
    {
        Assert.True(await game.CastAsync(game.Alice, spell));
        await game.ResolveAsync();
    }
}
