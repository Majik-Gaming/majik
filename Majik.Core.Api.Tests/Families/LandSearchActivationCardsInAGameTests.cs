using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// #6431 — the cards whose activated line searches their controller's library for one land, built by name. The cost is
/// paid as the ability is activated (CR 602.2b), the search, the move and the shuffle happen as it resolves
/// (CR 701.23, 701.24a, 608.2c), and Fabled Passage's untap comes after the shuffle.
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
public sealed class LandSearchActivationCardsInAGameTests
{
    private static readonly string[] Cohort =
    [
        "Fabled Passage", "Sakura-Tribe Elder", "Wayfarer's Bauble", "Mountain Valley", "Rocky Tar Pit",
        "Hobbit Hole", "Unexplored Territory", "Dawntreader Elk", "Embodiment of Spring", "Font of Fertility",
        "Frontier Guide", "Greenseeker", "Neverwinter Dryad", "Oashra Cultivator", "Silkwing Scout", "Urza's Cave",
        "Wanderer's Twig",
    ];

    // Every kind of near miss beside what each card finds: nonbasic lands with basic land types (CR 305.6), a basic
    // land with no basic land type (Wastes), a snow basic (CR 205.4a) and a card that is no land.
    private static readonly string[] Library =
    [
        "Temple Garden", "Forest", "Darksteel Citadel", "Wastes", "Grizzly Bears", "Snow-Covered Island",
        "Watery Grave", "Swamp", "Mountain", "Dryad Arbor",
    ];

    private static readonly string[] Basics = ["Forest", "Wastes", "Snow-Covered Island", "Swamp", "Mountain"];
    private static readonly string[] MountainOrForest = ["Temple Garden", "Forest", "Mountain", "Dryad Arbor"];
    private static readonly string[] SwampOrMountain = ["Watery Grave", "Swamp", "Mountain"];

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void EveryCardOfTheCohortIsPlayable_WithACompleteRecord(int seats)
    {
        CardPlayability.RefusedIn(Cohort, EmbeddedCardRepository.Shared, seats).Should().BeEmpty();
        foreach (var name in Cohort)
            CardRecords.All[name].Lines.Should().OnlyContain(line => line.IsProved);
    }

    public static TheoryData<string, string, bool> Cards() => new()
    {
        { "Fabled Passage", "", true },
        { "Sakura-Tribe Elder", "", true },
        { "Wayfarer's Bauble", "2", true },
        { "Mountain Valley", "", false },
        { "Rocky Tar Pit", "", false },
        { "Hobbit Hole", "", true },
        { "Unexplored Territory", "1", true },
        { "Evolving Wilds", "", true },
        { "Terramorphic Expanse", "", true },
        { "Vibrant Cityscape", "", true },
        { "Promising Vein", "1", true },
    };

    private static string[] Finds(string name) => name switch
    {
        "Mountain Valley" => MountainOrForest,
        "Rocky Tar Pit" => SwampOrMountain,
        _ => Basics,
    };

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public async Task PaysItsCostAsItIsActivated_ThenSearchesMovesAndShuffles(string name, string mana, bool tapped)
    {
        var finds = Finds(name);
        using var game = new TestGame(alice: new(Deck: Library), bob: new(Deck: ["Forest", "Forest"]), carol: new(Deck: ["Forest"]));
        var source = (Permanent)game.Place(game.Alice, name);
        source.ClearSummoningSickness();
        var shuffled = game.Record<LibraryShuffledEvent>();
        game.Script(game.Alice).QueueLibraryPick(offered => offered.First(c => c.Name == "Mountain"));
        if (mana.Length > 0) game.AddMana(game.Alice, mana);

        (await game.ActivateAsync(game.Alice, Search(source))).Should().BeTrue();

        source.Zone.Should().Be(ZoneType.Graveyard, "it is sacrificed as a cost (CR 602.2b)");
        game.Services.Stack.GetAll().Should().ContainSingle();
        game.Alice.Zones.Library.GetCards().Should().HaveCount(Library.Length);
        shuffled.Should().BeEmpty();

        await game.ResolveAsync();

        var found = game.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Should().ContainSingle().Which;
        found.Name.Should().Be("Mountain");
        found.Controller.Should().Be(game.Alice);
        found.IsTapped.Should().Be(tapped);
        shuffled.Should().ContainSingle().Which.Player.Should().BeSameAs(game.Alice);
        game.Script(game.Alice).LibraryPicksSeen.Should().ContainSingle()
            .Which.Candidates.Select(c => c.Name).Should().BeEquivalentTo(finds);
        game.Script(game.Bob).LibraryPicksSeen.Should().BeEmpty();
        game.Bob.Zones.Library.GetCards().Should().HaveCount(2);
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public async Task FindingNothing_KeepsTheCostPaidAndShufflesOnce(string name, string mana, bool tapped)
    {
        _ = tapped;
        foreach (var (library, decline) in new[] { (Library, true), (["Grizzly Bears", "Darksteel Citadel"], false), (Array.Empty<string>(), false) })
        {
            using var game = new TestGame(alice: new(Deck: library), bob: new(Deck: ["Forest"]));
            var source = (Permanent)game.Place(game.Alice, name);
            source.ClearSummoningSickness();
            var shuffled = game.Record<LibraryShuffledEvent>();
            if (decline) game.Script(game.Alice).QueueLibraryPick(_ => null);
            if (mana.Length > 0) game.AddMana(game.Alice, mana);

            (await game.ActivateAsync(game.Alice, Search(source))).Should().BeTrue();
            await game.ResolveAsync();

            source.Zone.Should().Be(ZoneType.Graveyard);
            game.Alice.Zones.Battlefield.GetCards().Should().BeEmpty();
            game.Alice.Zones.Library.GetCards().Should().HaveCount(library.Length);
            game.Script(game.Alice).LibraryPicksSeen.Should().ContainSingle("the search is still shown (CR 701.23a)");
            shuffled.Should().ContainSingle();
        }
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public async Task ACounteredActivation_KeepsItsCostAndSearchesNothing(string name, string mana, bool tapped)
    {
        _ = tapped;
        using var game = new TestGame(alice: new(Deck: Library), bob: new(Deck: ["Forest"]));
        var source = (Permanent)game.Place(game.Alice, name);
        source.ClearSummoningSickness();
        var shuffled = game.Record<LibraryShuffledEvent>();
        if (mana.Length > 0) game.AddMana(game.Alice, mana);
        (await game.ActivateAsync(game.Alice, Search(source))).Should().BeTrue();

        await ScenarioKit.Cast(game, game.Bob, "Tale's End", "1U", game.Services.Stack.Top!);
        await game.ResolveAsync();

        source.Zone.Should().Be(ZoneType.Graveyard);
        game.Alice.Zones.Battlefield.GetCards().Should().BeEmpty();
        game.Alice.Zones.Library.GetCards().Should().HaveCount(Library.Length);
        game.Script(game.Alice).LibraryPicksSeen.Should().BeEmpty();
        shuffled.Should().BeEmpty();
    }

    // CR 608.2c — "Then if you control four or more lands, untap that land." The sacrificed Passage does not count, the
    // found land does, and the untap follows the shuffle.
    [Theory]
    [InlineData(2, true)]
    [InlineData(3, false)]
    public async Task FabledPassage_UntapsTheFoundLandAfterTheShuffle_WithFourLands(int otherLands, bool staysTapped)
    {
        using var game = new TestGame(alice: new(Deck: ["Forest"]), bob: new(Deck: ["Forest"]));
        for (var i = 0; i < otherLands; i++) game.Place(game.Alice, "Island");
        var passage = (Permanent)game.Place(game.Alice, "Fabled Passage");
        var tappedAtShuffle = new List<bool>();
        game.Services.EventBus.Subscribe<LibraryShuffledEvent>(_ => tappedAtShuffle.Add(
            game.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Single(p => p.Name == "Forest").IsTapped));

        (await game.ActivateAsync(game.Alice, Search(passage))).Should().BeTrue();
        await game.ResolveAsync();

        var found = game.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Single(p => p.Name == "Forest");
        found.IsTapped.Should().Be(staysTapped);
        tappedAtShuffle.Should().Equal(true);
    }

    [Fact]
    public async Task FabledPassage_FindingNothingWithFourLands_UntapsNothing()
    {
        using var game = new TestGame(alice: new(Deck: ["Grizzly Bears"]), bob: new(Deck: ["Forest"]));
        var lands = Enumerable.Range(0, 4).Select(_ => (Permanent)game.Place(game.Alice, "Island")).ToList();
        using (game.Game.EnterScope()) foreach (var land in lands) Majik.Core.Primitives.Fx.Tap(land, game.Alice);
        var passage = (Permanent)game.Place(game.Alice, "Fabled Passage");

        (await game.ActivateAsync(game.Alice, Search(passage))).Should().BeTrue();
        await game.ResolveAsync();

        lands.Should().OnlyContain(land => land.IsTapped);
    }

    // CR 509.1h — the Elder blocks, is sacrificed and the attacker stays blocked.
    [Fact]
    public async Task SakuraTribeElder_CanBlockThenBeSacrificed()
    {
        using var game = new TestGame(alice: new(Deck: ["Forest"]), bob: new(Deck: ["Forest"]));
        var bears = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        bears.ClearSummoningSickness();
        var elder = (Permanent)game.Place(game.Alice, "Sakura-Tribe Elder");
        game.SetTurn(game.Bob);
        game.Script(game.Bob).QueueAttackers(new Majik.Core.Players.Agents.CombatPlan(
            [new(bears, game.Alice)]));
        game.Script(game.Alice).QueueBlockers(new Majik.Core.Players.Agents.BlockPlan([new(elder, bears)]));
        game.Script(game.Alice).QueuePriorityAt(Majik.Core.StateMachine.StepStateType.DeclareBlockers,
            _ => new Majik.Core.Players.Agents.PriorityAction.ActivateAbility(Search(elder), []));

        await game.RunTurnAsync(game.Bob);

        game.Alice.LifeTotal.Should().Be(20, "a blocked creature deals no damage to the player (CR 510.1c)");
        elder.Zone.Should().Be(ZoneType.Graveyard);
        bears.Zone.Should().Be(ZoneType.Battlefield);
        game.Alice.Zones.Battlefield.GetCards().Should().ContainSingle().Which.Name.Should().Be("Forest");
    }

    // CR 701.21a — the sacrifice made as a cost is a sacrifice: what watches for one sees it.
    [Fact]
    public async Task SakuraTribeElder_IsSacrificed_NotMerelyMoved()
    {
        using var game = new TestGame(alice: new(Deck: ["Forest"]), bob: new(Deck: ["Forest"]));
        var elder = (Permanent)game.Place(game.Alice, "Sakura-Tribe Elder");
        var sacrificed = game.Record<PermanentSacrificedEvent>();

        (await game.ActivateAsync(game.Alice, Search(elder))).Should().BeTrue();

        sacrificed.Should().ContainSingle();
    }

    [Theory]
    [InlineData("Promising Vein", 1)]
    [InlineData("Unexplored Territory", 1)]
    [InlineData("Vibrant Cityscape", 0)]
    public void TheLandsOtherLine_IsAsPrinted(string name, int manaAbilities)
    {
        using var game = new TestGame();
        var land = (Permanent)game.Place(game.Alice, name);

        land.Abilities.OfType<IManaAbility>().Should().HaveCount(manaAbilities);
        land.Abilities.OfType<ActivatedAbility>().Where(a => a is not IManaAbility).Should().ContainSingle();
    }

    // CR 702.29e — Halflingcycling finds a Halfling card and no land.
    [Fact]
    public async Task HobbitHole_HalflingcyclingFindsOnlyAHalfling()
    {
        using var game = new TestGame(alice: new(Deck: ["Forest", "Prosperous Innkeeper", "Grizzly Bears"]), bob: new(Deck: ["Forest"]));
        var hole = (Card)game.Place(game.Alice, "Hobbit Hole", ZoneType.Hand);
        var cycling = hole.Abilities.OfType<ActivatedAbility>().Single(a => a.ActivatedFrom == ZoneType.Hand);
        game.Script(game.Alice).QueueLibraryPick(offered => offered.Single());
        game.AddMana(game.Alice, "4");

        (await game.ActivateAsync(game.Alice, cycling)).Should().BeTrue();
        await game.ResolveAsync();

        game.Alice.Zones.Hand.GetCards().Select(c => c.Name).Should().Equal("Prosperous Innkeeper");
        hole.Zone.Should().Be(ZoneType.Graveyard);
    }

    private static ActivatedAbility Search(Permanent source) =>
        source.Abilities.OfType<ActivatedAbility>().Where(a => a is not IManaAbility && a.TargetRequests.Count == 0
                && a.ActivatedFrom is null or ZoneType.Battlefield)
            .Should().ContainSingle($"{source.Name} has one ability that searches from the battlefield").Subject;
}
