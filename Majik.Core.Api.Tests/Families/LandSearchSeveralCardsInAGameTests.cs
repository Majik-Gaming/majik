using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Decisions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// #6517 step 3 — spells and activated abilities that search their controller's library for up to two or three lands, or
/// for two that share a land type. The searcher may find fewer than the number, none included (CR 701.23b); what is found
/// moves at once (CR 603.6a, 701.23h) and the library is shuffled once (CR 701.24a).
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
public sealed class LandSearchSeveralCardsInAGameTests
{
    // Two basic Forests with different names and a nonbasic one, basics of the other types, a basic with no land type, a
    // nonbasic land with none and a card that is no land.
    private static readonly string[] Library =
    [
        "Forest", "Island", "Snow-Covered Forest", "Temple Garden", "Wastes", "Darksteel Citadel", "Grizzly Bears",
        "Plains", "Dryad Arbor", "Swamp", "Mountain",
    ];

    private static readonly string[] Basics =
        ["Forest", "Island", "Snow-Covered Forest", "Wastes", "Plains", "Swamp", "Mountain"];

    private static readonly string[] Forests = ["Forest", "Snow-Covered Forest", "Temple Garden", "Dryad Arbor"];

    public enum Ends
    {
        Untapped,
        Tapped,
        Hand,
    }

    // name, the mana its cost takes, how many it looks for, where they go, whether it is an activated ability.
    public static TheoryData<string, string, int, Ends, bool> Cards() => new()
    {
        { "Explosive Vegetation", "", 2, Ends.Tapped, false },
        { "Migration Path", "", 2, Ends.Tapped, false },
        { "Skyshroud Claim", "", 2, Ends.Untapped, false },
        { "Ranger's Path", "", 2, Ends.Tapped, false },
        { "Nissa's Expedition", "", 2, Ends.Tapped, false },
        { "Gaea's Bounty", "", 2, Ends.Hand, false },
        { "Seek the Horizon", "", 3, Ends.Hand, false },
        { "Burnished Hart", "3", 2, Ends.Tapped, true },
        { "Myriad Landscape", "2", 2, Ends.Tapped, true },
        { "Armillary Sphere", "2", 2, Ends.Hand, true },
        { "Wild-Field Scarecrow", "2", 2, Ends.Hand, true },
        { "Blighted Woodland", "3G", 2, Ends.Tapped, true },
        { "Dreamscape Artist", "2U", 2, Ends.Untapped, true },
    };

    private static string[] Finds(string name) =>
        name is "Skyshroud Claim" or "Ranger's Path" or "Gaea's Bounty" ? Forests : Basics;

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, false)]
    [InlineData(2, false)]
    [InlineData(2, true)]
    public async Task SplitBasics_UsesTheFirstPickForTheBattlefield(int count, bool preventEntry)
    {
        using var game = new TestGame();
        var player = game.Alice;
        var wanted = game.Place(player, "Wastes", ZoneType.Library);
        var sameName = game.Place(player, "Wastes", ZoneType.Library);
        game.Place(player, "Temple Garden", ZoneType.Library);
        var script = game.Script(player);
        script.QueueLibraryPick(options =>
        {
            options.Should().Equal(wanted, sameName);
            return count > 0 ? wanted : null;
        });
        script.QueueLibraryPick(options =>
        {
            options.Should().Equal(sameName);
            return count > 1 ? sameName : null;
        });
        if (preventEntry)
        {
            script.QueueYesNo(true);
            game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
                (move, _) => move.Card == wanted && move.ToZone == ZoneType.Battlefield,
                (move, _) => move,
                async (move, _, context) =>
                {
                    sameName.Zone.Should().Be(ZoneType.Library);
                    HiddenZoneReveals.IsPubliclyRevealed(sameName).Should().BeTrue();
                    return await context.Decisions.MayAsync(player, context.Game, "Prevent this entry?",
                        BotIntent.None, sourceName: null, context.Ct) ? null : move;
                }));
        }

        var log = new List<string>();
        game.Services.EventBus.Subscribe<CardRevealedEvent>(e => log.Add(e.Card == wanted ? "reveal first" : "reveal second"));
        game.Services.EventBus.Subscribe<CardMovedEvent>(e =>
        {
            if (e.FromZone == ZoneType.Library) log.Add(e.ToZone.ToString());
        });
        game.Services.EventBus.Subscribe<LibraryShuffledEvent>(_ => log.Add("shuffle"));
        var draws = game.Record<CardDrawnEvent>();
        await ScenarioKit.Cast(game, player, "Cultivate", "2G");
        await game.ResolveAsync();

        var expected = new List<string>();
        if (count > 0) expected.Add("reveal first");
        if (count == 2) expected.Add("reveal second");
        if (count > 0 && !preventEntry) expected.Add("Battlefield");
        if (count == 2) expected.Add("Hand");
        expected.Add("shuffle");
        log.Should().Equal(expected);
        script.LibraryPicksSeen.Should().HaveCount(count == 0 ? 1 : 2);
        script.YesNoAsked.Should().HaveCount(preventEntry ? 1 : 0);
        wanted.Zone.Should().Be(count > 0 && !preventEntry ? ZoneType.Battlefield : ZoneType.Library);
        if (count > 0 && !preventEntry) ((Permanent)wanted).IsTapped.Should().BeTrue();
        sameName.Zone.Should().Be(count == 2 ? ZoneType.Hand : ZoneType.Library);
        draws.Should().BeEmpty();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothBotsUseTheSplitToFindAMissingManaColor(bool shipped)
    {
        using var game = new TestGame();
        var player = game.Alice;
        game.Place(player, "Forest");
        game.Place(player, "Opt", ZoneType.Hand);
        game.Place(player, "Forest", ZoneType.Library);
        var island = game.Place(player, "Island", ZoneType.Library);
        game.SetAgent(player, shipped ? Majik.Bot.BotSeat.Create(player, "Search fixture", seed: 1, "heuristic")
            : new HeuristicBotAgent());
        await ScenarioKit.Cast(game, player, "Cultivate", "2G");
        await game.ResolveAsync();

        island.Zone.Should().Be(ZoneType.Battlefield);
        ((Permanent)island).IsTapped.Should().BeTrue();
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public void EveryCardOfTheCohortIsPlayable_WithACompleteRecord(int seats)
    {
        var cohort = Cards().Select(row => (string)row[0]).ToArray();
        CardPlayability.RefusedIn(cohort, EmbeddedCardRepository.Shared, seats).Should().BeEmpty();
        foreach (var name in cohort)
            CardRecords.All[name].Lines.Should().OnlyContain(line => line.IsProved);
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public async Task FindingNone_AsksOnce_AndShufflesOnce(string name, string mana, int count, Ends ends, bool activated)
    {
        _ = (count, ends);
        using var game = Game(Library);
        var shuffled = game.Record<LibraryShuffledEvent>();
        var revealed = game.Record<CardRevealedEvent>();
        game.Script(game.Alice).QueueLibraryPick(_ => null);

        await Play(game, game.Alice, name, mana, activated);
        await game.ResolveAsync();

        game.Script(game.Alice).LibraryPicksSeen.Should().ContainSingle()
            .Which.Candidates.Select(c => c.Name).Should().BeEquivalentTo(Finds(name));
        shuffled.Should().ContainSingle().Which.Player.Should().BeSameAs(game.Alice);
        game.Alice.Zones.Library.GetCards().Should().HaveCount(Library.Length);
        Lands(game.Alice).Should().BeEmpty();
        revealed.Should().BeEmpty();
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public async Task FindingOne_AndThenNone_MovesTheOne(string name, string mana, int count, Ends ends, bool activated)
    {
        _ = count;
        using var game = Game(Library);
        var shuffled = game.Record<LibraryShuffledEvent>();
        var revealed = game.Record<CardRevealedEvent>();
        game.Script(game.Alice).QueueLibraryPick(offered => offered.Single(c => c.Name == "Forest"));
        game.Script(game.Alice).QueueLibraryPick(_ => null);

        await Play(game, game.Alice, name, mana, activated);
        await game.ResolveAsync();

        var picks = game.Script(game.Alice).LibraryPicksSeen;
        picks.Should().HaveCount(2);
        picks[1].Candidates.Should().NotContain(c => c.Name == "Forest");
        shuffled.Should().ContainSingle();
        game.Alice.Zones.Library.GetCards().Should().HaveCount(Library.Length - 1);
        Ended(game.Alice, ends, ["Forest"]);
        revealed.Select(e => e.Card.Name).Should().Equal(ends == Ends.Hand ? ["Forest"] : []);
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public async Task FindingEveryOne_MovesThemTogether_AndShufflesOnce(string name, string mana, int count, Ends ends, bool activated)
    {
        using var game = Game(Library);
        var shuffled = game.Record<LibraryShuffledEvent>();
        var revealed = game.Record<CardRevealedEvent>();
        var moved = game.Record<CardMovedEvent>();
        string[] taken = ["Forest", "Snow-Covered Forest", .. count == 3 ? ["Plains"] : Array.Empty<string>()];
        foreach (var wanted in taken) game.Script(game.Alice).QueueLibraryPick(offered => offered.Single(c => c.Name == wanted));

        await Play(game, game.Alice, name, mana, activated);
        moved.Clear();
        await game.ResolveAsync();

        game.Script(game.Alice).LibraryPicksSeen.Should().HaveCount(count);
        shuffled.Should().ContainSingle().Which.Player.Should().BeSameAs(game.Alice);
        game.Alice.Zones.Library.GetCards().Should().HaveCount(Library.Length - count);
        Ended(game.Alice, ends, taken);
        revealed.Select(e => e.Card.Name).Should().Equal(ends == Ends.Hand ? taken : []);
        moved.Where(m => m.FromZone == ZoneType.Library).Should().HaveCount(count)
            .And.Subject.Select(m => m.Simultaneous).Distinct().Should().ContainSingle().Which.Should().NotBeNull();
        game.Script(game.Bob).LibraryPicksSeen.Should().BeEmpty();
        game.Bob.Zones.Library.GetCards().Should().HaveCount(2);
    }

    // Only one card to find: it is taken and nothing more is asked.
    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public async Task WithOneCardToFind_AsksOnce(string name, string mana, int count, Ends ends, bool activated)
    {
        _ = count;
        using var game = Game(["Forest", "Grizzly Bears"]);
        var shuffled = game.Record<LibraryShuffledEvent>();
        game.Script(game.Alice).QueueLibraryPick(offered => offered.Single());

        await Play(game, game.Alice, name, mana, activated);
        await game.ResolveAsync();

        game.Script(game.Alice).LibraryPicksSeen.Should().ContainSingle();
        shuffled.Should().ContainSingle();
        Ended(game.Alice, ends, ["Forest"]);
    }

    // CR 701.23a — a search with nothing to find is still shown, and still shuffles.
    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public async Task WithNothingToFind_ShowsTheSearch(string name, string mana, int count, Ends ends, bool activated)
    {
        _ = (count, ends);
        foreach (var library in new[] { new[] { "Grizzly Bears" }, [] })
        {
            using var game = Game(library);
            var shuffled = game.Record<LibraryShuffledEvent>();

            await Play(game, game.Alice, name, mana, activated);
            await game.ResolveAsync();

            game.Script(game.Alice).LibraryPicksSeen.Should().ContainSingle().Which.Candidates.Should().BeEmpty();
            shuffled.Should().ContainSingle();
            Lands(game.Alice).Should().BeEmpty();
        }
    }

    // CR 109.5, 102.2 — at three and four seats only the controller is asked and only their library is touched.
    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public async Task AtFourSeats_OnlyTheControllerSearches(string name, string mana, int count, Ends ends, bool activated)
    {
        _ = ends;
        TestSeat Seat() => new(Deck: ["Plains", "Forest", "Forest"]);
        using var game = new TestGame(Seat(), Seat(), Seat(), dave: Seat());
        var caster = game.Players[2];
        var shuffled = game.Record<LibraryShuffledEvent>();
        for (var i = 0; i < count; i++) game.Script(caster).QueueLibraryPick(offered => offered[0]);
        game.SetTurn(caster);

        await Play(game, caster, name, mana, activated);
        await game.ResolveAsync();

        shuffled.Should().ContainSingle().Which.Player.Should().BeSameAs(caster);
        foreach (var other in game.Players.Where(p => p != caster))
        {
            game.Script(other).LibraryPicksSeen.Should().BeEmpty();
            other.Zones.Library.GetCards().Should().HaveCount(3);
        }
    }

    // CR 701.6a, 602.2b — countered, nothing is searched and nothing is shuffled; the cost stays paid.
    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public async Task Countered_SearchesNothing(string name, string mana, int count, Ends ends, bool activated)
    {
        _ = (count, ends);
        using var game = Game(Library);
        var shuffled = game.Record<LibraryShuffledEvent>();

        await Play(game, game.Alice, name, mana, activated);
        await ScenarioKit.Cast(game, game.Bob, activated ? "Tale's End" : "Counterspell", activated ? "1U" : "UU", game.Services.Stack.Top!);
        await game.ResolveAsync();

        game.Script(game.Alice).LibraryPicksSeen.Should().BeEmpty();
        shuffled.Should().BeEmpty();
        game.Alice.Zones.Library.GetCards().Should().HaveCount(Library.Length);
    }

    // "That share a land type": the second card shares a type with the first, whatever it is called (CR 205.3i).
    [Theory]
    [InlineData("Forest", new[] { "Snow-Covered Forest" })]
    [InlineData("Snow-Covered Forest", new[] { "Forest" })]
    public async Task MyriadLandscape_OffersOnlyCardsSharingALandTypeWithTheFirst(string first, string[] offered)
    {
        using var game = Game(Library);
        game.Script(game.Alice).QueueLibraryPick(cards => cards.Single(c => c.Name == first));
        game.Script(game.Alice).QueueLibraryPick(cards => cards.Single());

        await Play(game, game.Alice, "Myriad Landscape", "2", activated: true);
        await game.ResolveAsync();

        game.Script(game.Alice).LibraryPicksSeen.Should().HaveCount(2)
            .And.Subject.Last().Candidates.Select(c => c.Name).Should().BeEquivalentTo(offered);
        Lands(game.Alice).Should().HaveCount(2);
    }

    // A Wastes has no land type, and there is only one Island: after either, nothing can join it and nothing is asked.
    [Theory]
    [InlineData("Wastes")]
    [InlineData("Island")]
    public async Task MyriadLandscape_WithNothingSharingAType_AsksNoMore(string first)
    {
        using var game = Game(Library);
        var shuffled = game.Record<LibraryShuffledEvent>();
        game.Script(game.Alice).QueueLibraryPick(cards => cards.Single(c => c.Name == first));

        await Play(game, game.Alice, "Myriad Landscape", "2", activated: true);
        await game.ResolveAsync();

        game.Script(game.Alice).LibraryPicksSeen.Should().ContainSingle();
        shuffled.Should().ContainSingle();
        Lands(game.Alice).Select(c => c.Name).Should().Equal(first);
    }

    // CR 614.12, 119.4 — two shock lands found together ask their controller one after the other; at 3 life only one of
    // the two payments of 2 can be made.
    [Theory]
    [InlineData(20, 16, 0)]
    [InlineData(3, 1, 1)]
    public async Task SkyshroudClaim_FindingTwoShockLands_PaysNoMoreThanTheLifeThere(int life, int left, int tapped)
    {
        using var game = Game(["Temple Garden", "Stomping Ground"]);
        game.Alice.LifeTotal = life;
        game.Script(game.Alice).QueueLibraryPick(offered => offered[0]);
        game.Script(game.Alice).QueueLibraryPick(offered => offered[0]);
        game.Script(game.Alice).QueueYesNo(true);
        game.Script(game.Alice).QueueYesNo(true);

        await Play(game, game.Alice, "Skyshroud Claim", "", activated: false);
        await game.ResolveAsync();

        Lands(game.Alice).Should().HaveCount(2);
        game.Alice.LifeTotal.Should().Be(left);
        Lands(game.Alice).Count(land => land.IsTapped).Should().Be(tapped);
    }

    // CR 603.6a — both lands are on the battlefield as the landfall abilities they caused are put on the stack.
    [Fact]
    public async Task ExplosiveVegetation_TriggersLandfallTwice_AfterOneShuffle()
    {
        using var game = Game(Library);
        var lynx = (Creature)game.Place(game.Alice, "Steppe Lynx");
        game.Script(game.Alice).QueueLibraryPick(offered => offered[0]);
        game.Script(game.Alice).QueueLibraryPick(offered => offered[0]);
        var shuffled = game.Record<LibraryShuffledEvent>();

        await Play(game, game.Alice, "Explosive Vegetation", "", activated: false);
        await game.ResolveAsync();
        await game.ResolveAsync();

        lynx.Power.Should().Be(4);
        shuffled.Should().ContainSingle();
    }

    // CR 707.10 — the copy searches for the player who controls the copy, the original for its caster.
    [Theory]
    [InlineData("Explosive Vegetation")]
    [InlineData("Skyshroud Claim")]
    public async Task ACopyOfTheSpell_SearchesItsControllersLibrary(string name)
    {
        using var game = new TestGame(alice: new(Deck: ["Forest", "Forest", "Forest"]), bob: new(Deck: ["Forest", "Forest", "Forest"]));
        var shuffled = game.Record<LibraryShuffledEvent>();
        foreach (var player in game.Players)
        {
            game.Script(player).QueueLibraryPick(offered => offered[0]);
            game.Script(player).QueueLibraryPick(offered => offered[0]);
        }
        game.SetTurn(game.Alice);

        await ScenarioKit.CastAndCopy(game, game.Alice, game.Bob, name, ManaOf(name));

        shuffled.Select(e => e.Player).Should().Equal([game.Bob, game.Alice], "the copy resolves first");
        foreach (var player in game.Players)
        {
            Lands(player).Should().HaveCount(2);
            player.Zones.Library.GetCards().Should().ContainSingle();
        }
    }

    // One pass over the library for the first card and one over the rest for each further card.
    [Fact]
    public async Task ALargeLibrary_UpToThree_FindsThree()
    {
        var library = Enumerable.Repeat("Forest", 40).Concat(Enumerable.Repeat("Grizzly Bears", 60)).ToArray();
        using var game = Game(library);
        for (var i = 0; i < 3; i++) game.Script(game.Alice).QueueLibraryPick(offered => offered[0]);

        await Play(game, game.Alice, "Seek the Horizon", "", activated: false);
        await game.ResolveAsync();

        game.Script(game.Alice).LibraryPicksSeen.Select(p => p.Candidates.Count).Should().Equal(40, 39, 38);
        game.Alice.Zones.Hand.GetCards().Should().HaveCount(3);
    }

    private static TestGame Game(string[] library) => new(alice: new(Deck: library), bob: new(Deck: ["Forest", "Forest"]));

    private static IReadOnlyList<Permanent> Lands(Player player) =>
        [.. player.Zones.Battlefield.GetCards().OfType<Permanent>()
            .Where(c => c.HasType(Majik.Core.Cards.Types.CardType.Land) && c.Name is not ("Myriad Landscape" or "Blighted Woodland"))];

    private static void Ended(Player player, Ends ends, string[] names)
    {
        if (ends == Ends.Hand)
        {
            player.Zones.Hand.GetCards().Select(c => c.Name).Should().BeEquivalentTo(names);
            Lands(player).Should().BeEmpty();
            return;
        }

        var found = Lands(player).Where(land => names.Contains(land.Name)).ToList();
        found.Select(c => c.Name).Should().BeEquivalentTo(names);
        found.Should().OnlyContain(land => land.IsTapped == (ends == Ends.Tapped) && land.Controller == player);
    }

    private static string ManaOf(string name) => SpellLines.Mana(EmbeddedCardRepository.Shared.GetByName(name)!.ManaCost);

    /// <summary>Casts the spell, or activates the search of the permanent, and leaves it on the stack.</summary>
    private static async Task Play(TestGame game, Player player, string name, string mana, bool activated)
    {
        if (!activated)
        {
            var card = game.Place(player, name, ZoneType.Hand);
            game.AddMana(player, ManaOf(name));
            (await game.CastAsync(player, card)).Should().BeTrue($"{name} is cast ({CardImplementation.RefusalOf(card)?.Reason})");
            return;
        }

        var source = (Permanent)game.Place(player, name);
        source.ClearSummoningSickness();
        // Dreamscape Artist discards a card and sacrifices a land that is not one it looks for.
        if (name == "Dreamscape Artist")
        {
            game.Place(player, "Memnite", ZoneType.Hand);
            game.Place(player, "Darksteel Citadel");
        }
        if (mana.Length > 0) game.AddMana(player, mana);
        (await game.ActivateAsync(player, LandSearchActivationProof.Search(source)))
            .Should().BeTrue($"{name} is activated ({CardImplementation.RefusalOf(source)?.Reason})");
    }
}
