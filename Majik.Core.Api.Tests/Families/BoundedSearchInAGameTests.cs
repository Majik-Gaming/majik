using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// Searches for a card of a colour or colorless, one card or another, and with a mana value ceiling (CR 105.2, 202.3,
/// 107.3a, 701.23): what is offered, what is shown, and that the library is shuffled whether or not a card is taken.
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("NotAGuard", "plays named cards")]
[WholeCards.OwnCardRows("what each bounded search offers, refuses and takes, its shuffles, and a Saga it puts in")]
public sealed class BoundedSearchInAGameTests
{
    private const string Zenith = "Green Sun's Zenith";

    // CR 202.3, 105.2: green and no more than X; a land's mana value is 0 and Dryad Arbor is green.
    [Theory]
    [InlineData(0, "Dryad Arbor")]
    [InlineData(1, "Dryad Arbor,Llanowar Elves")]
    [InlineData(3, "Dryad Arbor,Llanowar Elves,Qasali Pridemage,Grizzly Bears")]
    public async Task ZenithOffersGreenCreaturesUpToX_AndShufflesItselfAway(int x, string offered)
    {
        using var game = new TestGame();
        foreach (var name in new[] { "Dryad Arbor", "Llanowar Elves", "Qasali Pridemage", "Grizzly Bears", "Ornithopter", "Forest" })
            game.Place(game.Alice, name, ZoneType.Library);
        var seen = Offers(game, game.Alice);
        var shuffled = game.Record<LibraryShuffledEvent>();

        var zenith = await CastZenith(game, x);
        await game.ResolveAsync();

        seen.Should().ContainSingle().Which.Should().BeEquivalentTo(offered.Split(','));
        zenith.Zone.Should().Be(ZoneType.Library, "it shuffles itself into its owner's library");
        shuffled.Should().HaveCount(2, "one shuffle for the search and one for the spell");
        game.Alice.Zones.Graveyard.GetCards().Should().BeEmpty();
    }

    [Fact]
    public async Task AZenithThatFindsNothingStillShufflesBoth()
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Ornithopter", ZoneType.Library);
        var seen = Offers(game, game.Alice);
        var shuffled = game.Record<LibraryShuffledEvent>();

        var zenith = await CastZenith(game, 4);
        await game.ResolveAsync();

        seen.Should().ContainSingle().Which.Should().BeEmpty();
        zenith.Zone.Should().Be(ZoneType.Library);
        shuffled.Should().HaveCount(2);
    }

    // CR 603.6a: the creature the search puts onto the battlefield enters like any other.
    [Fact]
    public async Task ACreatureZenithPutsOntoTheBattlefieldSeesItsOwnEntry()
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Elvish Visionary", ZoneType.Library);
        game.Place(game.Alice, "Forest", ZoneType.Library);
        game.Script(game.Alice).QueueLibraryPick(options => options[0]);

        await CastZenith(game, 2);
        await game.ResolveAsync();

        game.Alice.Zones.Battlefield.GetCards().Select(card => card.Name).Should().Equal("Elvish Visionary");
        game.Alice.Zones.Hand.GetCards().Should().ContainSingle("its entry drew a card");
    }

    // CR 701.24c, 707.10: a copy is no card, so it moves nothing; the spell it copied is still on the stack.
    [Fact]
    public async Task ACopiedZenithLeavesTheOriginalOnTheStackUntilItResolves()
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Llanowar Elves", ZoneType.Library);
        game.Place(game.Alice, "Elvish Mystic", ZoneType.Library);
        game.Script(game.Alice).QueueLibraryPick(options => options[0]);
        game.Script(game.Alice).QueueLibraryPick(options => options[0]);
        var zenith = await CastZenith(game, 1);
        var original = game.Services.Stack.Top!;
        game.AddMana(game.Alice, "UU");
        (await game.CastAsync(game.Alice, game.Place(game.Alice, "Twincast", ZoneType.Hand), original)).Should().BeTrue();
        var originalAtEachShuffle = new List<ZoneType?>();
        game.Services.EventBus.Subscribe<LibraryShuffledEvent>(_ => originalAtEachShuffle.Add(zenith.Zone));

        await game.ResolveAsync();

        originalAtEachShuffle.Should().Equal([ZoneType.Stack, ZoneType.Stack, ZoneType.Stack, ZoneType.Library],
            "the copy shuffles for its search and for itself, then the original does the same");
        game.Alice.Zones.Battlefield.GetCards().Should().HaveCount(2);
        zenith.Zone.Should().Be(ZoneType.Library);
    }

    // CR 701.24c, 702.34a: flashback exiles the card instead, and its owner's library is shuffled all the same.
    [Fact]
    public async Task AZenithCastWithFlashbackIsExiledAndStillShufflesTwice()
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Llanowar Elves", ZoneType.Library);
        var zenith = game.Place(game.Alice, Zenith, ZoneType.Graveyard);
        game.AddMana(game.Alice, "3R");
        (await game.CastAsync(game.Alice, game.Place(game.Alice, "Past in Flames", ZoneType.Hand))).Should().BeTrue();
        await game.ResolveAsync();
        var shuffled = game.Record<LibraryShuffledEvent>();
        game.Script(game.Alice).QueueX(1);
        game.Script(game.Alice).QueueLibraryPick(options => options[0]);
        game.AddMana(game.Alice, "1G");

        (await game.ActAsync(game.Alice, new PriorityAction.CastSpell(zenith, [],
            AlternativeCost: new FlashbackAlternativeCost(ManaCost.Parse("{X}{G}"))))).Should().BeTrue();
        await game.ResolveAsync();

        zenith.Zone.Should().Be(ZoneType.Exile);
        game.Alice.Zones.Battlefield.GetCards().Select(card => card.Name).Should().Equal("Llanowar Elves");
        shuffled.Select(e => e.Player).Should().Equal(game.Alice, game.Alice);
    }

    [Fact]
    public async Task ACounteredZenithGoesToTheGraveyardAndShufflesNothing()
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Llanowar Elves", ZoneType.Library);
        var shuffled = game.Record<LibraryShuffledEvent>();
        var zenith = await CastZenith(game, 1);
        game.AddMana(game.Bob, "UU");
        (await game.CastAsync(game.Bob, game.Place(game.Bob, "Counterspell", ZoneType.Hand), game.Services.Stack.Top!))
            .Should().BeTrue();

        await game.ResolveAsync();

        zenith.Zone.Should().Be(ZoneType.Graveyard);
        shuffled.Should().BeEmpty();
    }

    // CR 614.1, 701.23b: a basic land or a Desert, the Desert not needing to be basic.
    [Fact]
    public async Task GreenbladeFindsABasicOrADesertAndGrowsWithDeserts()
    {
        using var game = new TestGame();
        foreach (var name in new[] { "Forest", "Sunscorched Desert", "Scrubland", "Grizzly Bears" })
            game.Place(game.Alice, name, ZoneType.Library);
        var seen = new List<string>();
        game.Script(game.Alice).QueueLibraryPick(options =>
        {
            seen.AddRange(options.Select(card => card.Name));
            return options.Single(card => card.Name == "Sunscorched Desert");
        });
        var revealed = game.Record<CardRevealedEvent>();
        game.Place(game.Alice, "Scavenger Grounds");

        var blade = (Creature)game.Enter(game.Alice, "Outcaster Greenblade");
        await game.ResolveAsync();

        seen.Should().BeEquivalentTo("Forest", "Sunscorched Desert");
        revealed.Should().ContainSingle();
        game.Alice.Zones.Hand.GetCards().Select(card => card.Name).Should().Equal("Sunscorched Desert");
        (blade.Power, blade.Toughness).Should().Be((2, 3), "one Desert on the battlefield");
    }

    // CR 603.5, 701.23b: the Spellseeker's controller may decline the whole search. The card found moves to hand as a
    // card moving, which what watches for that sees.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SpellseekersSearchIsOptionalAndBoundedAtTwo(bool searches)
    {
        using var game = new TestGame();
        foreach (var name in new[] { "Opt", "Counterspell", "Divination", "Grizzly Bears" })
            game.Place(game.Alice, name, ZoneType.Library);
        var seen = new List<string>();
        game.Script(game.Alice).QueueLibraryPick(options =>
        {
            seen.AddRange(options.Select(card => card.Name));
            return options[0];
        });
        var shuffled = game.Record<LibraryShuffledEvent>();
        var moved = game.Record<CardMovedEvent>();
        game.Script(game.Alice).QueueYesNo(searches);

        game.Enter(game.Alice, "Spellseeker");
        await game.ResolveAsync();

        seen.Should().BeEquivalentTo(searches ? ["Opt", "Counterspell"] : Array.Empty<string>());
        shuffled.Should().HaveCount(searches ? 1 : 0);
        moved.Count(e => e.ToZone == ZoneType.Hand && e.FromZone == ZoneType.Library).Should().Be(searches ? 1 : 0);
    }

    // CR 105.2, 201.2: colorless, so no colored creature and no noncreature; a declined pick shuffles.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task EyeFindsOnlyColorlessCreatures(bool takes)
    {
        using var game = new TestGame();
        foreach (var name in new[] { "Ornithopter", "Llanowar Elves", "Sol Ring", "Forest" })
            game.Place(game.Alice, name, ZoneType.Library);
        var seen = new List<string>();
        game.Script(game.Alice).QueueLibraryPick(options =>
        {
            seen.AddRange(options.Select(card => card.Name));
            return takes ? options[0] : null;
        });
        var shuffled = game.Record<LibraryShuffledEvent>();
        var revealed = game.Record<CardRevealedEvent>();
        var eye = game.Place(game.Alice, "Eye of Ugin");
        game.AddMana(game.Alice, "7");

        (await game.ActivateAsync(game.Alice, eye.Abilities.OfType<ActivatedAbility>().Single())).Should().BeTrue();
        await game.ResolveAsync();

        seen.Should().Equal("Ornithopter");
        shuffled.Should().ContainSingle();
        revealed.Should().HaveCount(takes ? 1 : 0);
        game.Alice.Zones.Hand.GetCards().Should().HaveCount(takes ? 1 : 0);
    }

    // CR 702.126a: the artifact tapped to improvise pays one mana, and X is what was announced, not what was paid with mana.
    [Fact]
    public async Task AnArtifactTappedForWhirPaysOnce_AndXCountsWhatWasAnnounced()
    {
        using var game = new TestGame();
        foreach (var name in new[] { "Ornithopter", "Sol Ring", "Mind Stone", "Grizzly Bears" })
            game.Place(game.Alice, name, ZoneType.Library);
        var seen = Offers(game, game.Alice);
        var ring = (Permanent)game.Place(game.Alice, "Ornithopter");
        var whir = game.Place(game.Alice, "Whir of Invention", ZoneType.Hand);
        // {X}{U}{U}{U} with X = 1: the three blue from mana, the X from the tapped Ornithopter.
        game.Script(game.Alice).QueueX(1);
        game.Script(game.Alice).QueueFromBattlefield(ring);
        game.Script(game.Alice).QueueFromBattlefield((ICard?)null);
        game.AddMana(game.Alice, "UUU");

        (await game.CastAsync(game.Alice, whir)).Should().BeTrue();
        ring.IsTapped.Should().BeTrue();
        await game.ResolveAsync();

        seen.Should().ContainSingle().Which.Should().BeEquivalentTo("Ornithopter", "Sol Ring");
    }

    // CR 101.2, 701.23f: limited to the top four cards, a search neither sees nor takes the fifth.
    [Theory]
    [InlineData(Zenith)]
    [InlineData("Whir of Invention")]
    public async Task ASearchLimitedToFourCardsNeverReachesTheFifth(string spell)
    {
        using var game = new TestGame();
        foreach (var _ in Enumerable.Range(0, 4)) game.Place(game.Alice, "Forest", ZoneType.Library);
        game.Place(game.Alice, spell == Zenith ? "Llanowar Elves" : "Sol Ring", ZoneType.Library);
        game.Services.Effects.Register(RuleEffects.LimitLibrarySearch(
            (Permanent)game.Place(game.Bob, "Hill Giant"), topCards: 4));
        var seen = Offers(game, game.Alice);
        var card = game.Place(game.Alice, spell, ZoneType.Hand);
        game.Script(game.Alice).QueueX(3);
        game.AddMana(game.Alice, spell == Zenith ? "3G" : "3UUU");

        (await game.CastAsync(game.Alice, card)).Should().BeTrue();
        await game.ResolveAsync();

        seen.Should().ContainSingle().Which.Should().BeEmpty();
        game.Alice.Zones.Battlefield.GetCards().Should().BeEmpty();
    }

    // CR 701.23b, 701.20a, 701.24a: the other old factory cards the same search finishes.
    [Theory]
    [InlineData("Trinket Mage", "Ornithopter,Sol Ring")]
    [InlineData("Ranger of Eos", "Llanowar Elves,Ornithopter")]
    public async Task AnEntrySearchByManaValueRevealsAndShuffles(string name, string offered)
    {
        using var game = new TestGame();
        foreach (var card in new[] { "Ornithopter", "Sol Ring", "Llanowar Elves", "Grizzly Bears", "Mind Stone" })
            game.Place(game.Alice, card, ZoneType.Library);
        var seen = new List<string>();
        game.Script(game.Alice).QueueLibraryPick(options =>
        {
            seen.AddRange(options.Select(card => card.Name));
            return options[0];
        });
        game.Script(game.Alice).QueueLibraryPick(_ => null);
        game.Script(game.Alice).QueueYesNo(true);
        var shuffled = game.Record<LibraryShuffledEvent>();

        game.Enter(game.Alice, name);
        await game.ResolveAsync();

        seen.Should().BeEquivalentTo(offered.Split(','));
        shuffled.Should().ContainSingle();
        game.Alice.Zones.Hand.GetCards().Should().ContainSingle();
    }

    // CR 601.2f, 107.3a: the other two bounded searches of a spell; Reshape's sacrifice is part of its cost.
    [Theory]
    [InlineData("Chord of Calling", "2GGG", "Llanowar Elves,Grizzly Bears,Ornithopter")]
    [InlineData("Reshape", "2UU", "Ornithopter,Sol Ring,Mind Stone")]
    public async Task ABoundedSpellOffersOnlyWhatFitsUnderX(string name, string mana, string offered)
    {
        using var game = new TestGame();
        foreach (var card in new[] { "Llanowar Elves", "Grizzly Bears", "Craw Wurm", "Ornithopter", "Sol Ring", "Mind Stone",
                     "Obelisk of Urd" })
            game.Place(game.Alice, card, ZoneType.Library);
        var seen = Offers(game, game.Alice);
        var sacrificed = game.Place(game.Alice, "Ornithopter");
        var spell = game.Place(game.Alice, name, ZoneType.Hand);
        game.Script(game.Alice).QueueX(2);
        game.AddMana(game.Alice, mana);

        (await game.CastAsync(game.Alice, spell)).Should().BeTrue();
        await game.ResolveAsync();

        seen.Should().ContainSingle().Which.Should().BeEquivalentTo(offered.Split(','));
        sacrificed.Zone.Should().Be(name == "Reshape" ? ZoneType.Graveyard : ZoneType.Battlefield);
    }

    // CR 702.155a: a read-ahead Saga found and put onto the battlefield asks for its chapter.
    [Theory]
    [InlineData("Wargate")]
    [InlineData("Zur the Enchanter")]
    public async Task ASagaFoundByAManaValueSearchAsksForItsChapter(string route)
    {
        const string saga = "Founding the Third Path";
        using var game = new TestGame();
        foreach (var name in new[] { "Forest", "Forest", saga }) game.Place(game.Alice, name, ZoneType.Library);
        game.Script(game.Alice).QueueLibraryPick(options => options.Single(card => card.Name == saga));
        game.Script(game.Alice).QueueMode(1);
        // Chapter II: target player mills four cards.
        game.Script(game.Alice).QueueTargets([game.Bob]);

        if (route == "Wargate")
        {
            var spell = game.Place(game.Alice, route, ZoneType.Hand);
            game.Script(game.Alice).QueueX(2);
            game.AddMana(game.Alice, "2GWU");
            (await game.CastAsync(game.Alice, spell)).Should().BeTrue();
            await game.ResolveAsync();
        }
        else
        {
            var zur = (Permanent)game.Place(game.Alice, route);
            zur.ClearSummoningSickness();
            game.Script(game.Alice).QueueYesNo(true);
            game.Script(game.Alice).QueueAttackers(new CombatPlan([new(zur, game.Bob)]));
            await game.RunTurnAsync(game.Alice, turn: 2);
        }

        var found = (Permanent)game.Alice.Zones.Battlefield.GetCards().Single(card => card.Name == saga);
        found.SagaState!.LoreCounters.Should().Be(2);
    }

    internal static bool SearchesThenShufflesItselfIn(string line) =>
        line.StartsWith("Search your library for ", StringComparison.Ordinal)
        && line.EndsWith(" into its owner's library.", StringComparison.Ordinal);

    /// <summary>The printed search finds its card and the spell is then in its owner's library, two shuffles in all.</summary>
    internal static async Task PlaySearchThenShuffleItselfIn(string name, int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        NodePilot.Table.Count();
        var line = EmbeddedCardRepository.Shared.GetByName(name)!.OracleText!;
        var search = new QualifiedLibrarySearchObserver(line[..line.IndexOf(". Shuffle ", StringComparison.Ordinal)]
            .Replace("Search ", "search ", StringComparison.Ordinal));
        var found = search.Arrange(game, game.Alice, resolutions: 1);
        var shuffled = game.Record<LibraryShuffledEvent>();
        var spell = game.Place(game.Alice, name, ZoneType.Hand);
        game.Script(game.Alice).QueueX(2);
        game.AddMana(game.Alice, "2G");

        (await game.CastAsync(game.Alice, spell)).Should().BeTrue();
        await game.ResolveAsync();

        found.Should().ContainSingle().Which.Zone.Should().Be(ZoneType.Battlefield);
        spell.Zone.Should().Be(ZoneType.Library);
        shuffled.Select(e => e.Player).Should().Equal(game.Alice, game.Alice);
    }

    private static List<List<string>> Offers(TestGame game, Player player)
    {
        var seen = new List<List<string>>();
        game.Script(player).QueueLibraryPick(options =>
        {
            seen.Add([.. options.Select(card => card.Name)]);
            return null;
        });
        return seen;
    }

    private static async Task<Card> CastZenith(TestGame game, int x)
    {
        var zenith = game.Place(game.Alice, Zenith, ZoneType.Hand);
        game.Script(game.Alice).QueueX(x);
        game.AddMana(game.Alice, $"{x}G");
        (await game.CastAsync(game.Alice, zenith)).Should().BeTrue();
        return zenith;
    }
}
