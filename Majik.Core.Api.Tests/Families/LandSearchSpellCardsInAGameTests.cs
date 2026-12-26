using FluentAssertions;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// #6517 step 2 — the instants and sorceries whose one instruction searches their controller's library for one land,
/// cast by name. The search, the move and the one shuffle happen as the spell resolves (CR 608.2c, 701.23, 701.24a),
/// and "you" is the spell's controller (CR 109.5).
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
public sealed class LandSearchSpellCardsInAGameTests
{
    private static readonly string[] Cohort =
    [
        "Farseek", "Nature's Lore", "Three Visits", "Lay of the Land", "Natural Connection", "Safewright Quest",
        "Shared Roots", "Sylvan Scrying", "Untamed Wilds", "Beneath the Sands",
    ];

    // Beside what each card finds: nonbasic lands with basic land types (CR 305.6), a basic land with no basic land
    // type (Wastes), a snow basic (CR 205.4a), a nonbasic land with none, a land creature and a card that is no land.
    private static readonly string[] Library =
    [
        "Temple Garden", "Forest", "Darksteel Citadel", "Wastes", "Grizzly Bears", "Snow-Covered Island",
        "Watery Grave", "Swamp", "Mountain", "Plains", "Dryad Arbor",
    ];

    private static readonly string[] Basics = ["Forest", "Wastes", "Snow-Covered Island", "Swamp", "Mountain", "Plains"];
    private static readonly string[] Forests = ["Temple Garden", "Forest", "Dryad Arbor"];

    // Never the plain Forest or Dryad Arbor: Farseek names four of the five basic land types.
    private static readonly string[] NotForestOnly =
        ["Temple Garden", "Snow-Covered Island", "Watery Grave", "Swamp", "Mountain", "Plains"];

    private static readonly string[] ForestOrPlains = ["Temple Garden", "Forest", "Plains", "Dryad Arbor"];

    private static readonly string[] EveryLand =
    [
        "Temple Garden", "Forest", "Darksteel Citadel", "Wastes", "Snow-Covered Island", "Watery Grave", "Swamp",
        "Mountain", "Plains", "Dryad Arbor",
    ];

    public enum Ends
    {
        Untapped,
        Tapped,
        Hand,
    }

    public static TheoryData<string, Ends> Cards() => new()
    {
        { "Farseek", Ends.Tapped },
        { "Nature's Lore", Ends.Untapped },
        { "Three Visits", Ends.Untapped },
        { "Lay of the Land", Ends.Hand },
        { "Natural Connection", Ends.Tapped },
        { "Safewright Quest", Ends.Hand },
        { "Shared Roots", Ends.Tapped },
        { "Sylvan Scrying", Ends.Hand },
        { "Untamed Wilds", Ends.Untapped },
        { "Beneath the Sands", Ends.Tapped },
    };

    private static string[] Finds(string name) => name switch
    {
        "Farseek" => NotForestOnly,
        "Nature's Lore" or "Three Visits" => Forests,
        "Safewright Quest" => ForestOrPlains,
        "Sylvan Scrying" => EveryLand,
        _ => Basics,
    };

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public void EveryCardOfTheCohortIsPlayable_WithACompleteRecord(int seats)
    {
        CardPlayability.RefusedIn(Cohort, EmbeddedCardRepository.Shared, seats).Should().BeEmpty();
        foreach (var name in Cohort)
            CardRecords.All[name].Lines.Should().OnlyContain(line => line.IsProved);
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public async Task SearchesMovesAndShufflesAsItResolves(string name, Ends ends)
    {
        using var game = new TestGame(alice: new(Deck: Library), bob: new(Deck: ["Forest", "Forest"]), carol: new(Deck: ["Forest"]));
        var shuffled = game.Record<LibraryShuffledEvent>();
        var revealed = game.Record<CardRevealedEvent>();
        var wanted = Finds(name)[0];
        game.Script(game.Alice).QueueLibraryPick(offered => offered.Single(c => c.Name == wanted));
        // Temple Garden asks for 2 life as it enters; answered no, it enters tapped.
        var shockLand = wanted == "Temple Garden";
        if (shockLand && ends != Ends.Hand) game.Script(game.Alice).QueueYesNo(false);

        var spell = await Cast(game, game.Alice, name);
        game.Alice.Zones.Library.GetCards().Should().HaveCount(Library.Length, "a spell searches as it resolves (CR 608.2)");
        shuffled.Should().BeEmpty();
        await game.ResolveAsync();

        game.Script(game.Alice).LibraryPicksSeen.Should().ContainSingle()
            .Which.Candidates.Select(c => c.Name).Should().BeEquivalentTo(Finds(name));
        shuffled.Should().ContainSingle().Which.Player.Should().BeSameAs(game.Alice);
        game.Alice.Zones.Library.GetCards().Should().HaveCount(Library.Length - 1);
        spell.Zone.Should().Be(ZoneType.Graveyard);
        game.Script(game.Bob).LibraryPicksSeen.Should().BeEmpty();
        game.Bob.Zones.Library.GetCards().Should().HaveCount(2);
        if (ends == Ends.Hand)
        {
            game.Alice.Zones.Hand.GetCards().Select(c => c.Name).Should().Equal(wanted);
            game.Alice.Zones.Battlefield.GetCards().Should().BeEmpty();
            revealed.Should().ContainSingle("a card put into the hand is revealed (CR 701.20a)").Which.Card.Name.Should().Be(wanted);
        }
        else
        {
            var found = game.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Should().ContainSingle().Which;
            found.Name.Should().Be(wanted);
            found.Controller.Should().Be(game.Alice);
            found.IsTapped.Should().Be(ends == Ends.Tapped || shockLand);
            revealed.Should().BeEmpty("a land put onto the battlefield is seen there, not revealed");
        }
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public async Task APlainBasicLand_EntersAsPrinted(string name, Ends ends)
    {
        using var game = new TestGame(alice: new(Deck: ["Plains", "Forest"]), bob: new(Deck: ["Forest"]));
        var wanted = name == "Farseek" ? "Plains" : "Forest";
        game.Script(game.Alice).QueueLibraryPick(offered => offered.Single(c => c.Name == wanted));

        await Cast(game, game.Alice, name);
        await game.ResolveAsync();

        var card = game.Players.SelectMany(p => p.Zones.Hand.GetCards().Concat(p.Zones.Battlefield.GetCards()))
            .Should().ContainSingle().Which;
        card.Name.Should().Be(wanted);
        if (ends == Ends.Hand) card.Zone.Should().Be(ZoneType.Hand);
        else ((Permanent)card).IsTapped.Should().Be(ends == Ends.Tapped);
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public async Task FindingNothing_ShowsTheSearchAndShufflesOnce(string name, Ends ends)
    {
        _ = ends;
        foreach (var (library, decline) in new[] { (Library, true), (["Grizzly Bears"], false), (Array.Empty<string>(), false) })
        {
            using var game = new TestGame(alice: new(Deck: library), bob: new(Deck: ["Forest"]));
            var shuffled = game.Record<LibraryShuffledEvent>();
            var revealed = game.Record<CardRevealedEvent>();
            if (decline) game.Script(game.Alice).QueueLibraryPick(_ => null);

            var spell = await Cast(game, game.Alice, name);
            await game.ResolveAsync();

            spell.Zone.Should().Be(ZoneType.Graveyard);
            game.Alice.Zones.Battlefield.GetCards().Should().BeEmpty();
            game.Alice.Zones.Hand.GetCards().Should().BeEmpty();
            game.Alice.Zones.Library.GetCards().Should().HaveCount(library.Length);
            game.Script(game.Alice).LibraryPicksSeen.Should().ContainSingle("the search is still shown (CR 701.23a)");
            shuffled.Should().ContainSingle();
            revealed.Should().BeEmpty();
        }
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public async Task ACounteredSpell_SearchesNothingAndShufflesNothing(string name, Ends ends)
    {
        _ = ends;
        using var game = new TestGame(alice: new(Deck: Library), bob: new(Deck: ["Forest"]));
        var shuffled = game.Record<LibraryShuffledEvent>();
        var spell = await Cast(game, game.Alice, name);

        await ScenarioKit.Cast(game, game.Bob, "Counterspell", "UU", game.Services.Stack.Top!);
        await game.ResolveAsync();

        spell.Zone.Should().Be(ZoneType.Graveyard);
        game.Alice.Zones.Battlefield.GetCards().Should().BeEmpty();
        game.Alice.Zones.Hand.GetCards().Should().BeEmpty();
        game.Alice.Zones.Library.GetCards().Should().HaveCount(Library.Length);
        game.Script(game.Alice).LibraryPicksSeen.Should().BeEmpty();
        shuffled.Should().BeEmpty();
    }

    // CR 707.10 — the copy searches for the player who controls the copy, the original for its caster.
    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public async Task ACopyOfTheSpell_SearchesItsControllersLibrary(string name, Ends ends)
    {
        _ = ends;
        using var game = new TestGame(alice: new(Deck: ["Plains", "Forest"]), bob: new(Deck: ["Plains", "Forest"]), carol: new(Deck: ["Forest"]));
        var shuffled = game.Record<LibraryShuffledEvent>();
        foreach (var player in new[] { game.Alice, game.Bob })
            game.Script(player).QueueLibraryPick(offered => offered[0]);
        game.SetTurn(game.Alice);

        await ScenarioKit.CastAndCopy(game, game.Alice, game.Bob, name, ManaOf(name));

        shuffled.Select(e => e.Player).Should().Equal([game.Bob, game.Alice], "the copy resolves first");
        foreach (var player in new[] { game.Alice, game.Bob })
        {
            game.Script(player).LibraryPicksSeen.Should().ContainSingle();
            player.Zones.Library.GetCards().Should().ContainSingle();
        }
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public async Task AtFourSeats_OnlyTheCasterSearches(string name, Ends ends)
    {
        _ = ends;
        TestSeat Seat() => new(Deck: ["Plains", "Forest"]);
        using var game = new TestGame(Seat(), Seat(), Seat(), dave: Seat());
        var caster = game.Players[3];
        var shuffled = game.Record<LibraryShuffledEvent>();
        game.Script(caster).QueueLibraryPick(offered => offered[0]);
        game.SetTurn(caster);

        await Cast(game, caster, name);
        await game.ResolveAsync();

        shuffled.Should().ContainSingle().Which.Player.Should().BeSameAs(caster);
        foreach (var other in game.Players.Take(3))
        {
            game.Script(other).LibraryPicksSeen.Should().BeEmpty();
            other.Zones.Library.GetCards().Should().HaveCount(2);
        }
    }

    // CR 614.12 — a shock land found by a search asks its controller as it enters; paying 2 life, it enters untapped
    // from an untapped search and still tapped from a tapped one.
    [Theory]
    [InlineData("Nature's Lore", true, false, 18)]
    [InlineData("Nature's Lore", false, true, 20)]
    [InlineData("Farseek", true, true, 18)]
    [InlineData("Farseek", false, true, 20)]
    public async Task AShockLandFound_AsksForTwoLife(string name, bool pays, bool tapped, int life)
    {
        using var game = new TestGame(alice: new(Deck: ["Temple Garden"]), bob: new(Deck: ["Forest"]));
        game.Script(game.Alice).QueueLibraryPick(offered => offered.Single());
        game.Script(game.Alice).QueueYesNo(pays);

        await Cast(game, game.Alice, name);
        await game.ResolveAsync();

        game.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Should().ContainSingle().Which.IsTapped.Should().Be(tapped);
        game.Alice.LifeTotal.Should().Be(life);
    }

    // CR 614.1c — Containment Priest exiles the found nontoken creature instead. CR 614.17 — Grafdigger's Cage: a
    // creature card cannot enter from a library, so it stays there. CR 701.24a — one shuffle either way.
    [Theory]
    [InlineData("Containment Priest", ZoneType.Exile)]
    [InlineData("Grafdigger's Cage", ZoneType.Library)]
    public async Task AFoundLandThatDoesNotEnter_StillShufflesOnce(string replacement, ZoneType ends)
    {
        using var game = new TestGame(new TestSeat(Deck: ["Dryad Arbor"]), new TestSeat(Deck: ["Forest"]));
        await ScenarioKit.PutReplacement(game, game.Bob, replacement);
        var arbor = game.Alice.Zones.Library.GetCards().Single();
        var shuffled = game.Record<LibraryShuffledEvent>();
        game.Script(game.Alice).QueueLibraryPick(offered => offered.Single());

        await Cast(game, game.Alice, "Nature's Lore");
        await game.ResolveAsync();

        arbor.Zone.Should().Be(ends);
        game.Alice.Zones.Battlefield.GetCards().Should().BeEmpty();
        shuffled.Should().ContainSingle();
    }

    // CR 305.6 — Farseek names four basic land types: a library with only a Forest has nothing for it.
    [Fact]
    public async Task Farseek_NeverFindsAPlainForest()
    {
        using var game = new TestGame(alice: new(Deck: ["Forest", "Grizzly Bears"]), bob: new(Deck: ["Forest"]));
        var shuffled = game.Record<LibraryShuffledEvent>();

        await Cast(game, game.Alice, "Farseek");
        await game.ResolveAsync();

        game.Script(game.Alice).LibraryPicksSeen.Should().ContainSingle().Which.Candidates.Should().BeEmpty();
        game.Alice.Zones.Library.GetCards().Should().HaveCount(2);
        shuffled.Should().ContainSingle();
    }

    private static string ManaOf(string name) => SpellLines.Mana(EmbeddedCardRepository.Shared.GetByName(name)!.ManaCost);

    private static async Task<Card> Cast(TestGame game, Player player, string name)
    {
        var card = game.Place(player, name, ZoneType.Hand);
        game.AddMana(player, ManaOf(name));
        (await game.CastAsync(player, card)).Should().BeTrue($"{name} is cast ({CardImplementation.RefusalOf(card)?.Reason})");
        return card;
    }
}
