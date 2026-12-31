using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

/// <summary>
/// The other printed lines of the cards of <see cref="LibraryRevealInAGameTests"/>, each in a real game: what the
/// player chooses, what enters together, and what an emblem, a chapter or a second trigger does.
/// </summary>
[Trait("NotAGuard", "plays named cards")]
[OwnCardRows("checks bottom order and the other printed lines beside the reveal")]
public sealed class LibraryRevealCardLinesInAGameTests
{
    private const string Mana = "{W}{W}{W}{W}{U}{U}{U}{U}{B}{B}{B}{B}{R}{R}{R}{R}{G}{G}{G}{G}{C}{C}{C}{C}{C}{C}{C}{C}";

    private static TestGame Table(string[]? top = null, int seats = 2, string mana = Mana)
    {
        string[] library = [.. top ?? [], .. Enumerable.Repeat("Mountain", 20)];
        var game = new TestGame(alice: new(Deck: library), bob: new(Deck: library),
            carol: seats > 2 ? new() : null, dave: seats > 3 ? new() : null);
        foreach (var player in game.Players) game.AddMana(player, mana);
        game.SetTurn(game.Alice);
        return game;
    }

    private static string[] Names(IEnumerable<ICard> cards) => [.. cards.Select(card => card.Name)];

    private static string[] Bottom(TestGame game, int count) => Names(game.Alice.Zones.Library.GetCards().TakeLast(count));

    private static LoyaltyAbility Loyalty(ICard card, int change) =>
        card.Abilities.OfType<LoyaltyAbility>().Single(ability => ability.LoyaltyChange == change);

    private static Task<bool> LoyaltyAsync(TestGame game, ICard card, int change, params object[] targets)
    {
        if (targets.Length > 0) game.Script(game.Alice).QueueTargets(targets);
        return game.ActAsync(game.Alice, new PriorityAction.ActivateLoyaltyAbility(Loyalty(card, change), []));
    }

    private static IActivatedAbility Activated(ICard card) =>
        card.Abilities.OfType<IActivatedAbility>().First(ability => ability is not IManaAbility);

    /// <summary>CR 401.4: "put the rest on the bottom of your library in any order".</summary>
    [Theory]
    [InlineData("Augur of Bolas", 2, "Grizzly Bears", "Plains", "Forest")]
    [InlineData("Augur of Bolas", 4, "Grizzly Bears", "Plains", "Forest")]
    [InlineData("Glint-Nest Crane", 2, "Grizzly Bears", "Plains", "Forest", "Island")]
    [InlineData("Tezzeret, Agent of Bolas", 2, "Grizzly Bears", "Plains", "Forest", "Island", "Swamp")]
    [InlineData("Goblin Charbelcher", 2, "Grizzly Bears", "Shock", "Forest")]
    [InlineData("Goblin Charbelcher", 4, "Grizzly Bears", "Shock", "Forest")]
    [InlineData("Recross the Paths", 2, "Grizzly Bears", "Shock", "Elvish Mystic", "Forest")]
    public async Task TheRest_GoesOnTheBottomInTheOrderItsPlayerChooses(string card, int seats, params string[] top)
    {
        using var game = Table(top, seats);
        var script = game.Script(game.Alice);
        script.QueueChoice(offered => [.. offered.Reverse()]);
        script.QueueClashTopOrBottom(true);
        script.OtherTargets = request => [.. request.CandidatesIn(game.Context(game.Alice)).Take(request.MinTargets)];

        if (card == "Recross the Paths")
            (await game.CastAsync(game.Alice, game.Place(game.Alice, card, ZoneType.Hand))).Should().BeTrue();
        else if (card.StartsWith("Tezzeret", StringComparison.Ordinal))
            (await LoyaltyAsync(game, game.Place(game.Alice, card), +1)).Should().BeTrue();
        else if (card == "Goblin Charbelcher")
            (await game.ActivateAsync(game.Alice, Activated(game.Place(game.Alice, card)), game.Bob)).Should().BeTrue();
        else await game.EnterAsync(game.Alice, card);
        await game.ResolveAsync();

        var rest = card == "Recross the Paths" ? top[..^1] : top;
        Bottom(game, rest.Length).Should().Equal(rest.Reverse());
        if (card == "Goblin Charbelcher") game.Bob.LifeTotal.Should().Be(18);
    }

    [Fact]
    public async Task Tezzeret_MayLeaveTheArtifact_AndTakesTheOneChosen()
    {
        foreach (var take in new[] { null, "Mind Stone" })
        {
            using var game = Table(["Sol Ring", "Mind Stone", "Plains", "Forest", "Island"]);
            game.Script(game.Alice).QueueLibraryPick(found => found.FirstOrDefault(card => card.Name == take));

            (await LoyaltyAsync(game, game.Place(game.Alice, "Tezzeret, Agent of Bolas"), +1)).Should().BeTrue();
            await game.ResolveAsync();

            Names(game.Alice.Zones.Hand.GetCards()).Should().Equal(take is null ? [] : [take]);
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task VivienReid_Emblem_BoostsYourCreaturesForTheRestOfTheGame(int seats)
    {
        using var game = Table(seats: seats);
        var vivien = (Planeswalker)game.Place(game.Alice, "Vivien Reid");
        var mine = (Creature)game.Place(game.Alice, "Grizzly Bears");
        var theirs = (Creature)game.Place(game.Bob, "Grizzly Bears");
        vivien.AddLoyalty(3);

        (await LoyaltyAsync(game, vivien, -8)).Should().BeTrue();
        await game.ResolveAsync();
        var later = (Creature)await game.EnterAsync(game.Alice, "Elvish Mystic");
        await game.ResolveAsync();

        vivien.Zone.Should().Be(ZoneType.Graveyard);
        (mine.GetEffectivePower(), mine.GetEffectiveToughness()).Should().Be((4, 4));
        (later.GetEffectivePower(), later.GetEffectiveToughness()).Should().Be((3, 3));
        (theirs.GetEffectivePower(), theirs.GetEffectiveToughness()).Should().Be((2, 2));
        foreach (var keyword in new[] { "Vigilance", "Trample", "Indestructible" })
        {
            Majik.Core.Combat.CombatAbilities.HasKeyword(mine, keyword).Should().BeTrue(keyword);
            Majik.Core.Combat.CombatAbilities.HasKeyword(theirs, keyword).Should().BeFalse(keyword);
        }
    }

    [Fact]
    public async Task VivienReid_DestroysACreatureThatWasGivenFlying()
    {
        using var game = Table();
        var vivien = game.Place(game.Alice, "Vivien Reid");
        var bear = game.Place(game.Bob, "Grizzly Bears");
        (await game.CastAsync(game.Alice, game.Place(game.Alice, "Jump", ZoneType.Hand), bear)).Should().BeTrue();
        await game.ResolveAsync();

        (await LoyaltyAsync(game, vivien, -3, bear)).Should().BeTrue();
        await game.ResolveAsync();

        bear.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task WrennAndSeven_PutsTheChosenLandsTappedAndTogether(int count)
    {
        using var game = Table();
        var wrenn = game.Place(game.Alice, "Wrenn and Seven");
        var lands = new[] { "Forest", "Island", "Swamp" }.Select(name => game.Place(game.Alice, name, ZoneType.Hand)).ToArray();
        var shock = game.Place(game.Alice, "Shock", ZoneType.Hand);
        game.Script(game.Alice).QueueChoice(offered => [.. offered.Take(count)]);

        (await LoyaltyAsync(game, wrenn, 0)).Should().BeTrue();
        await game.ResolveAsync();

        lands.Take(count).Should().OnlyContain(land => land.Zone == ZoneType.Battlefield && ((Permanent)land).IsTapped);
        lands.Skip(count).Append(shock).Should().OnlyContain(card => card.Zone == ZoneType.Hand);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task StoneforgeMystic_MayPutTheChosenEquipment_Unattached(bool puts)
    {
        using var game = Table();
        var mystic = (Permanent)game.Place(game.Alice, "Stoneforge Mystic");
        mystic.ClearSummoningSickness();
        var splitter = game.Place(game.Alice, "Bonesplitter", ZoneType.Hand);
        var hammer = (Permanent)game.Place(game.Alice, "Loxodon Warhammer", ZoneType.Hand);
        game.Script(game.Alice).QueueFromHand(offered => puts ? offered.Single(card => card == hammer) : null);

        (await game.ActivateAsync(game.Alice, Activated(mystic))).Should().BeTrue();
        await game.ResolveAsync();

        splitter.Zone.Should().Be(ZoneType.Hand);
        hammer.Zone.Should().Be(puts ? ZoneType.Battlefield : ZoneType.Hand);
        hammer.AttachedTo.Should().BeNull();
    }

    /// <summary>CR 603.4: each trigger asks what was spent on the object that entered; neither uses the mana up. A new
    /// object was not cast.</summary>
    [Fact]
    public async Task Vibrance_CastWithRedAndGreen_DoesBoth_AndNothingWhenItComesBack()
    {
        using var game = Table(["Forest"], mana: "{R}{R}{R}{G}{G}");
        var vibrance = game.Place(game.Alice, "Vibrance", ZoneType.Hand);
        var script = game.Script(game.Alice);
        script.OtherTargets = _ => [game.Bob];
        script.OtherMode = 0;

        (await game.CastAsync(game.Alice, vibrance)).Should().BeTrue();
        await game.ResolveAsync();

        (game.Bob.LifeTotal, game.Alice.LifeTotal, game.Alice.Zones.Hand.Count).Should().Be((17, 22, 1));

        game.Leave(vibrance, ZoneType.Exile);
        game.MoveOntoBattlefield(game.Alice, vibrance);
        await game.ResolveAsync();
        (game.Bob.LifeTotal, game.Alice.LifeTotal).Should().Be((17, 22));
    }

    [Fact]
    public async Task Wistfulness_CastWithGreenAndBlue_DoesBoth()
    {
        using var game = Table(["Forest", "Plains"], mana: "{G}{G}{G}{U}{U}");
        var ring = game.Place(game.Bob, "Sol Ring");
        var wistfulness = game.Place(game.Alice, "Wistfulness", ZoneType.Hand);
        game.Place(game.Alice, "Shock", ZoneType.Hand);
        var drawn = game.Record<CardDrawnEvent>();
        var script = game.Script(game.Alice);
        script.OtherTargets = _ => [ring];
        script.OtherMode = 0;

        (await game.CastAsync(game.Alice, wistfulness)).Should().BeTrue();
        await game.ResolveAsync();

        ring.Zone.Should().Be(ZoneType.Exile);
        drawn.Should().HaveCount(2);
    }

    /// <summary>CR 700.2a: a mode with no legal target can't be chosen.</summary>
    [Fact]
    [ExpectsContainedFault]
    public async Task Bushwhack_Fight_NeedsBothTargets()
    {
        using var game = Table();
        game.Place(game.Alice, "Grizzly Bears");
        var script = game.Script(game.Alice);
        script.OtherMode = 1;

        (await game.CastAsync(game.Alice, game.Place(game.Alice, "Bushwhack", ZoneType.Hand))).Should().BeTrue();
        await game.ResolveAsync();

        script.LibraryPicksSeen.Should().ContainSingle("the search is the only mode there is without an opposing creature");
    }

    [Fact]
    public async Task Bushwhack_ALandThatIsACreatureFights()
    {
        using var game = Table();
        var vault = game.Place(game.Alice, "Mutavault");
        var mystic = game.Place(game.Bob, "Elvish Mystic");
        (await game.ActivateAsync(game.Alice, Activated(vault))).Should().BeTrue();
        await game.ResolveAsync();
        game.Script(game.Alice).OtherMode = 1;

        (await game.CastAsync(game.Alice, game.Place(game.Alice, "Bushwhack", ZoneType.Hand), vault, mystic)).Should().BeTrue();
        await game.ResolveAsync();

        mystic.Zone.Should().Be(ZoneType.Graveyard);
        vault.Zone.Should().Be(ZoneType.Battlefield);
    }

    /// <summary>CR 120.2b, 702.15b: the target is the source of the damage.</summary>
    [Fact]
    public async Task Asmoranomardicadaistinaculdacar_TheTargetDealsTheDamage()
    {
        using var game = Table();
        var cook = game.Place(game.Alice, "Asmoranomardicadaistinaculdacar");
        game.Place(game.Alice, "Gingerbrute");
        game.Place(game.Alice, "Gingerbrute");
        var nighthawk = game.Place(game.Bob, "Vampire Nighthawk");

        (await game.ActivateAsync(game.Alice, Activated(cook), nighthawk)).Should().BeTrue();
        await game.ResolveAsync();

        nighthawk.Zone.Should().Be(ZoneType.Graveyard);
        (game.Alice.LifeTotal, game.Bob.LifeTotal).Should().Be((20, 26));
    }

    /// <summary>CR 603.6a: the permanents enter together, so one that watches sees the others.</summary>
    [Fact]
    public async Task GenesisWave_ThePermanentsEnterTogether()
    {
        using var game = Table(["Soul Warden", "Grizzly Bears", "Elvish Mystic"]);
        var script = game.Script(game.Alice);
        script.QueueX(3);
        foreach (var name in new[] { "Grizzly Bears", "Elvish Mystic", "Soul Warden" })
            script.QueueLibraryPick(found => found.First(card => card.Name == name));

        (await game.CastAsync(game.Alice, game.Place(game.Alice, "Genesis Wave", ZoneType.Hand))).Should().BeTrue();
        await game.ResolveAsync();

        game.Alice.LifeTotal.Should().Be(22);
    }

    /// <summary>Each card is exiled as it is revealed; then all enter together, and then the players shuffle.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task IndomitableCreativity_ExilesEachCard_ThenAllEnterTogether(int seats)
    {
        using var game = Table(["Shock", "Soul Warden", "Shock", "Ornithopter"], seats);
        var script = game.Script(game.Alice);
        script.QueueX(3);
        ICard[] targets = [game.Place(game.Alice, "Sol Ring"), game.Place(game.Alice, "Mind Stone"), game.Place(game.Bob, "Sol Ring")];
        script.QueueTargets(targets);
        var moves = game.Record<CardMovedEvent>();
        var shuffles = game.Record<LibraryShuffledEvent>();

        (await game.CastAsync(game.Alice, game.Place(game.Alice, "Indomitable Creativity", ZoneType.Hand))).Should().BeTrue();
        await game.ResolveAsync();

        targets.Should().OnlyContain(card => card.Zone == ZoneType.Graveyard);
        moves.Where(move => move.ToZone is ZoneType.Exile or ZoneType.Battlefield).Select(move => move.ToZone)
            .Should().Equal(Enumerable.Repeat(ZoneType.Exile, 3).Concat(Enumerable.Repeat(ZoneType.Battlefield, 3)));
        Names(game.Alice.Zones.Battlefield.GetCards()).Should().BeEquivalentTo("Soul Warden", "Ornithopter");
        Names(game.Bob.Zones.Battlefield.GetCards()).Should().BeEquivalentTo("Soul Warden");
        (game.Alice.LifeTotal, game.Bob.LifeTotal).Should().Be((22, 22), "each Soul Warden sees the two others enter");
        shuffles.Should().HaveCount(2);
    }

    /// <summary>CR 601.2c: "X target ..." takes X targets, neither fewer nor more, and X is at most the number there are.</summary>
    [Theory]
    [InlineData("Indomitable Creativity")]
    [InlineData("By Force")]
    [InlineData("Doppelgang")]
    public async Task XTargets_AreExactlyX(string card)
    {
        using var game = Table();
        ICard[] rings = [game.Place(game.Bob, "Sol Ring"), game.Place(game.Bob, "Mind Stone")];
        var script = game.Script(game.Alice);

        script.QueueX(2);
        script.QueueTargets([rings[0]]);
        (await game.CastAsync(game.Alice, game.Place(game.Alice, card, ZoneType.Hand))).Should().BeFalse("one target for X = 2");

        // Three is more than there are, so the player is asked again.
        script.QueueX(3);
        script.QueueX(2);
        script.QueueTargets(rings);
        (await game.CastAsync(game.Alice, game.Place(game.Alice, card, ZoneType.Hand))).Should().BeTrue();
        script.TargetRequestsSeen[^1].Should().Match<TargetRequest>(request => request.MinTargets == 2 && request.MaxTargets == 2);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task HuntsmansRedemption_ThirdChapter_PumpsTheTargetsChosen(int seats)
    {
        using var game = Table(seats: seats);
        var mine = (Creature)game.Place(game.Alice, "Grizzly Bears");
        var theirs = (Creature)game.Place(game.Bob, "Elvish Mystic");
        var script = game.Script(game.Alice);
        script.QueueFromBattlefield((ICard?)null);
        script.OtherTargets = _ => [theirs];
        var saga = (Permanent)await game.EnterAsync(game.Alice, "The Huntsman's Redemption");
        await game.ResolveAsync();

        for (var chapter = 2; chapter <= 3; chapter++)
        {
            CountersService.Add(saga, Majik.Core.Counters.CounterType.Lore);
            await game.ResolveAsync();
        }

        script.TargetRequestsSeen[^1].Should().Match<TargetRequest>(request => request.MinTargets == 0 && request.MaxTargets == 2);
        (theirs.GetEffectivePower(), theirs.GetEffectiveToughness()).Should().Be((3, 3));
        Majik.Core.Combat.CombatAbilities.HasKeyword(theirs, "Trample").Should().BeTrue();
        mine.GetEffectivePower().Should().Be(2);
        saga.Zone.Should().Be(ZoneType.Graveyard);
    }

    /// <summary>"If you do": with no creature sacrificed there is no search.</summary>
    [Fact]
    public async Task HuntsmansRedemption_SecondChapter_SearchesOnlyAfterASacrifice()
    {
        using var game = Table(["Grizzly Bears"]);
        var script = game.Script(game.Alice);
        script.QueueFromBattlefield((ICard?)null);
        var saga = (Permanent)await game.EnterAsync(game.Alice, "The Huntsman's Redemption");
        await game.ResolveAsync();

        CountersService.Add(saga, Majik.Core.Counters.CounterType.Lore);
        await game.ResolveAsync();

        script.LibraryPicksSeen.Should().BeEmpty();
    }

    [Fact]
    public async Task Atraxa_TakesAnArtifactCreatureForOneOfItsTypesOnly()
    {
        using var game = Table(["Ornithopter", "Shock", "Forest", "Forest", "Forest", "Forest", "Forest", "Forest", "Forest", "Forest"]);

        await game.EnterAsync(game.Alice, "Atraxa, Grand Unifier");
        await game.ResolveAsync();

        Names(game.Alice.Zones.Hand.GetCards()).Should().BeEquivalentTo("Ornithopter", "Shock", "Forest");
    }

    [Fact]
    public async Task LupinflowerVillage_MayRevealNothing()
    {
        using var game = Table(["Suntail Hawk"]);
        game.Script(game.Alice).QueueLibraryPick(_ => null);
        var shown = game.Record<CardRevealedEvent>();

        (await game.ActivateAsync(game.Alice, Activated(game.Place(game.Alice, "Lupinflower Village")))).Should().BeTrue();
        await game.ResolveAsync();

        shown.Should().BeEmpty();
        game.Alice.Zones.Hand.Count.Should().Be(0);
    }
}
