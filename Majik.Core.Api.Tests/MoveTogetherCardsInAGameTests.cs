using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Game.Offering;
using Majik.Core.Rules;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

/// <summary>
/// Rules 401.4, 603.6a, 614.1, 903.9b: the cards whose instruction moves several objects at once, each played at two and
/// four seats, and what can happen to one object of the batch and not to the others (a commander its owner puts into
/// the command zone, a creature that cannot enter, an entry that is replaced).
/// </summary>
[Trait("NotAGuard", "plays named cards")]
[WholeCards.OwnCardRows("one object of a simultaneous move goes elsewhere and the others still arrive together")]
public sealed class MoveTogetherCardsInAGameTests
{
    private static TestGame Table(int seats, string[] library, string[]? opponents = null, string[]? commanders = null)
    {
        TestSeat Other() => new(Deck: opponents, Commanders: commanders is null ? null : ["Isamaru, Hound of Konda"]);
        var game = new TestGame(new(Deck: [.. library, .. Enumerable.Repeat("Mountain", 20)], Commanders: commanders), Other(),
            seats > 2 ? Other() : null, dave: seats > 3 ? Other() : null,
            format: commanders is null ? GameFormat.Modern : GameFormat.Commander);
        foreach (var player in game.Players)
            game.AddMana(player, "{W}{W}{W}{W}{U}{U}{U}{U}{B}{B}{B}{B}{R}{R}{R}{R}{G}{G}{G}{G}{C}{C}{C}{C}{C}{C}{C}{C}");
        game.SetTurn(game.Alice);
        return game;
    }

    private static IEnumerable<string> Names(IEnumerable<ICard> cards) => cards.Select(card => card.Name);

    // The front face, for a card that also has a land on its back.
    private static async Task CastAsync(TestGame game, string card)
    {
        var spell = game.Place(game.Alice, card, ZoneType.Hand);
        (await game.ActAsync(game.Alice, new PriorityAction.CastSpell(spell, [], MdfcBackFace: false))).Should().BeTrue();
        await game.ResolveAsync();
    }

    private static async Task CastFromExileAsync(TestGame game, string from, ICard card)
    {
        var way = new ExileCastAlternativeCost(from, ((Card)card).RuntimeExileCastCost!);
        (await game.ActAsync(game.Alice, new PriorityAction.CastSpell(card, [], AlternativeCost: way))).Should().BeTrue();
        await game.ResolveAsync();
    }

    private static async Task LoyaltyAsync(TestGame game, Card card, int change)
    {
        var ability = card.Abilities.OfType<LoyaltyAbility>().Single(a => a.LoyaltyChange == change);
        (await game.ActAsync(game.Alice, new PriorityAction.ActivateLoyaltyAbility(ability, []))).Should().BeTrue();
        await game.ResolveAsync();
    }

    // The moves into a zone as announced: every one of a batch carries the same marker (CR 603.10a).
    private static List<CardMovedEvent> Watch(TestGame game, ZoneType to)
    {
        var moves = new List<CardMovedEvent>();
        game.Services.EventBus.Subscribe<CardMovedEvent>(e => { if (e.ToZone == to) moves.Add(e); });
        return moves;
    }

    private static void ShouldBeOneEvent(List<CardMovedEvent> moves, int count)
    {
        moves.Should().HaveCount(count);
        moves[0].Simultaneous.Should().NotBeNull();
        moves.Should().OnlyContain(move => ReferenceEquals(move.Simultaneous, moves[0].Simultaneous));
    }

    // ── One object of the batch goes elsewhere ──────────────────────────

    [Theory]
    [InlineData("Brainstorm", 2, true)]
    [InlineData("Brainstorm", 4, true)]
    [InlineData("Brainstorm", 2, false)]
    [InlineData("Jace, the Mind Sculptor", 2, true)]
    [InlineData("Jace, the Mind Sculptor", 4, true)]
    [InlineData("Jace, the Mind Sculptor", 2, false)]
    public async Task ACommanderPutBackFirst_TheOtherCardIsStillOnTop(string card, int seats, bool toCommandZone)
    {
        using var game = Table(seats, ["Shock", "Forest", "Island", "Swamp"], commanders: ["Isamaru, Hound of Konda"]);
        var isamaru = game.Place(game.Alice, game.CommandersOf(game.Alice)[0], ZoneType.Hand);
        var script = game.Script(game.Alice);
        script.QueueChoice(hand => [.. hand.Where(c => c == (object)isamaru), .. hand.Where(c => ((ICard)c).Name == "Shock")]);
        script.QueueYesNo(toCommandZone);

        if (card == "Brainstorm") await CastAsync(game, card);
        else await LoyaltyAsync(game, game.Place(game.Alice, card), 0);

        isamaru.Zone.Should().Be(toCommandZone ? ZoneType.Command : ZoneType.Library);
        string[] top = toCommandZone ? ["Shock", "Swamp"] : [isamaru.Name, "Shock", "Swamp"];
        Names(game.Alice.Zones.Library.GetCards()).Take(top.Length).Should().Equal(top);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task CollectedCompany_ACreatureThatIsReplaced_IsExiled_AndTheRestIsOrdered(int seats)
    {
        using var game = Table(seats, ["Elvish Mystic", "Grizzly Bears", "Shock", "Forest", "Island", "Swamp"]);
        game.Place(game.Bob, "Containment Priest");
        var script = game.Script(game.Alice);
        script.QueueLibraryPick(found => found.Single(c => c.Name == "Grizzly Bears"));
        script.QueueLibraryPick(found => found.Single(c => c.Name == "Elvish Mystic"));
        var exiled = Watch(game, ZoneType.Exile);
        script.QueueChoice(cards => [.. cards.Reverse()]);

        await CastAsync(game, "Collected Company");

        ShouldBeOneEvent(exiled, 2);
        Names(game.Alice.Zones.Battlefield.GetCards()).Should().BeEmpty();
        Names(game.Alice.Zones.Library.GetCards().TakeLast(4)).Should().Equal("Swamp", "Island", "Forest", "Shock");
    }

    [Fact]
    public async Task CollectedCompany_ACreatureThatCannotEnter_StaysInTheLibrary_AndIsOrderedWithTheRest()
    {
        using var game = Table(2, ["Elvish Mystic", "Grizzly Bears", "Shock", "Forest", "Island", "Swamp"]);
        game.Place(game.Bob, "Grafdigger's Cage");
        var script = game.Script(game.Alice);
        script.QueueLibraryPick(found => found.Single(c => c.Name == "Grizzly Bears"));
        script.QueueLibraryPick(found => found.Single(c => c.Name == "Elvish Mystic"));
        script.QueueChoice(cards => [.. cards.Reverse()]);

        await CastAsync(game, "Collected Company");

        game.Alice.Zones.Battlefield.GetCards().Should().BeEmpty();
        Names(game.Alice.Zones.Library.GetCards().TakeLast(6))
            .Should().Equal("Swamp", "Island", "Forest", "Shock", "Grizzly Bears", "Elvish Mystic");
    }

    // ── The card taken is the one chosen, not the first ─────────────────

    [Theory]
    [InlineData("Anticipate", "Island")]
    [InlineData("Stock Up", "Island", "Plains")]
    [InlineData("Peer Through Depths", "Divination")]
    [InlineData("Ancient Stirrings", "Sol Ring")]
    [InlineData("Silundi Vision", "Divination")]
    public async Task TheChosenCardsAreTaken(string card, params string[] picks)
    {
        foreach (var seats in new[] { 2, 4 })
        {
            string[] looked = card switch
            {
                "Peer Through Depths" or "Silundi Vision" => ["Shock", "Forest", "Divination", "Island", "Swamp"],
                "Ancient Stirrings" => ["Forest", "Shock", "Sol Ring", "Elvish Mystic", "Grizzly Bears"],
                _ => ["Shock", "Forest", "Island", "Swamp", "Plains"],
            };
            using var game = Table(seats, looked);
            var script = game.Script(game.Alice);
            if (picks.Length > 1)
                script.QueueChoice(found => found.OfType<ICard>().Where(card => picks.Contains(card.Name)).ToArray());
            else
                script.QueueLibraryPick(found => found.Single(card => card.Name == picks[0]));

            await CastAsync(game, card);

            Names(game.Alice.Zones.Hand.GetCards()).Should().Equal(picks);
            game.Alice.Zones.Library.GetCards().Count().Should().Be(25 - picks.Length);
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task Vivien_ExilesTheChosenCreatureFaceDown_AndItCanBeCast(int seats)
    {
        using var game = Table(seats, ["Shock", "Grizzly Bears", "Forest", "Island"]);
        var script = game.Script(game.Alice);
        script.QueueFromRevealed((_, found) => found.Single(c => c.Name == "Grizzly Bears"));
        script.QueueChoice(cards => [.. cards.Reverse()]);

        await LoyaltyAsync(game, game.Place(game.Alice, "Vivien, Champion of the Wilds"), -2);

        var bears = (Card)game.Alice.Zones.Exile.GetCards().Single();
        bears.Name.Should().Be("Grizzly Bears");
        bears.IsExiledFaceDown.Should().BeTrue();
        bears.MayLookAtFaceDownExile(game.Alice).Should().BeTrue();
        bears.MayLookAtFaceDownExile(game.Bob).Should().BeFalse();
        var offer = Assert.Single(CastOptions.Candidates(game.Alice, game.Context(game.Alice)), way => way.Card == bears);
        offer.ManaCost.ToBraceString().Should().Be("{1}{G}");
        Assert.DoesNotContain(CastOptions.Candidates(game.Bob, game.Context(game.Bob)), way => way.Card == bears);
        Names(game.Alice.Zones.Library.GetCards().TakeLast(2)).Should().Equal("Forest", "Shock");
        var casts = game.Record<SpellCastEvent>();
        await CastFromExileAsync(game, "Vivien, Champion of the Wilds", bears);
        Assert.IsType<Majik.Core.Spells.Spell>(Assert.Single(casts).Spell).ManaSpent.Total.Should().Be(2);
        bears.Zone.Should().Be(ZoneType.Battlefield);
    }

    // ── Each card's own game ────────────────────────────────────────────

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task JaceTheMindSculptor_TheUltimateExilesTheLibrary_AndTheHandBecomesTheLibrary(int seats)
    {
        using var game = Table(seats, [], opponents: ["Shock", "Forest", "Island"]);
        game.Place(game.Bob, "Swamp", ZoneType.Hand);
        game.Place(game.Bob, "Plains", ZoneType.Hand);
        var jace = (Planeswalker)game.Place(game.Alice, "Jace, the Mind Sculptor");
        jace.AddLoyalty(12);
        game.Script(game.Alice).OtherTargets = _ => [game.Bob];
        var exiled = Watch(game, ZoneType.Exile);

        await LoyaltyAsync(game, jace, -12);

        ShouldBeOneEvent(exiled, 3);
        Names(game.Bob.Zones.Library.GetCards()).Should().BeEquivalentTo("Swamp", "Plains");
        game.Bob.Zones.Hand.GetCards().Should().BeEmpty();
        game.Alice.Zones.Library.GetCards().Should().HaveCount(20, "only the target player's library");
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task OblivionSower_ExilesFourTogether_AndTheChosenLandsEnterTogether(int seats)
    {
        using var game = Table(seats, [], opponents: ["Forest", "Shock", "Island", "Grizzly Bears", "Swamp"]);
        var script = game.Script(game.Alice);
        script.OtherTargets = _ => [game.Bob];
        script.QueueChoice(lands => lands);
        var exiled = Watch(game, ZoneType.Exile);
        var entered = Watch(game, ZoneType.Battlefield);

        await CastAsync(game, "Oblivion Sower");

        ShouldBeOneEvent(exiled, 4);
        ShouldBeOneEvent([.. entered.Where(move => move.FromZone == ZoneType.Exile)], 2);
        Names(game.Alice.Zones.Battlefield.GetCards()).Should().BeEquivalentTo("Oblivion Sower", "Forest", "Island");
        Names(game.Bob.Zones.Library.GetCards()).Should().Equal("Swamp");
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task UlamogTheCeaselessHunger_ExilesTwentyTogether(int seats)
    {
        using var game = Table(seats, [], opponents: [.. Enumerable.Repeat("Forest", 23)]);
        var ulamog = game.Place(game.Alice, "Ulamog, the Ceaseless Hunger");
        ((Permanent)ulamog).ClearSummoningSickness();
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new AttackerDeclaration((Creature)ulamog, game.Bob)]));
        var exiled = Watch(game, ZoneType.Exile);

        await game.RunTurnAsync(game.Alice);

        ShouldBeOneEvent(exiled, 20);
        game.Bob.Zones.Library.GetCards().Should().HaveCount(3);
        game.Players.Skip(2).Should().OnlyContain(p => p.Zones.Library.Count == 23);
    }

    [Theory]
    [InlineData("Bonehoard Dracosaur", 2)]
    [InlineData("Bonehoard Dracosaur", 4)]
    [InlineData("Harnfel, Horn of Bounty", 2)]
    [InlineData("Harnfel, Horn of Bounty", 4)]
    [InlineData("Hugs, Grisly Guardian", 2)]
    [InlineData("Hugs, Grisly Guardian", 4)]
    [InlineData("March of Reckless Joy", 2)]
    [InlineData("March of Reckless Joy", 4)]
    public async Task ExiledTogether_AndBothMayBePlayed(string card, int seats)
    {
        using var game = Table(seats, ["Shock", "Forest"]);
        var alice = game.Alice;
        var exiled = Watch(game, ZoneType.Exile);
        switch (card)
        {
            case "Bonehoard Dracosaur":
                game.Place(alice, card);
                await game.BeginStepAsync(StepStateType.Upkeep);
                await game.ResolveAsync();
                game.SetTurn(alice);
                break;
            case "Harnfel, Horn of Bounty":
                var horn = game.Place(alice, "Birgi, God of Storytelling", ZoneType.Hand);
                game.Script(alice).QueueChoiceIndex(1);
                (await game.CastAsync(alice, horn)).Should().BeTrue();
                await game.ResolveAsync();
                game.Place(alice, "Swamp", ZoneType.Hand);
                var harnfel = alice.Zones.Battlefield.GetCards().OfType<Card>().Single(c => c.Name == card);
                (await game.ActivateAsync(alice, harnfel.Abilities.OfType<IActivatedAbility>().Single())).Should().BeTrue();
                await game.ResolveAsync();
                break;
            default:
                game.Script(alice).QueueX(2);
                await CastAsync(game, card);
                break;
        }

        ShouldBeOneEvent([.. exiled.Where(move => move.FromZone == ZoneType.Library)], 2);
        if (card == "Bonehoard Dracosaur")
            Names(alice.Zones.Battlefield.GetCards()).Should().Contain(["Dinosaur Token", "Treasure Token"]);
        var shock = alice.Zones.Exile.GetCards().Single(c => c.Name == "Shock");
        var forest = alice.Zones.Exile.GetCards().Single(c => c.Name == "Forest");
        game.AddMana(alice, "{R}");
        (await game.ActAsync(alice, new PriorityAction.PlayLand(forest))).Should().BeTrue();
        game.Script(alice).QueueTargets([game.Bob]);
        await CastFromExileAsync(game, card, shock);
        game.Bob.LifeTotal.Should().Be(18);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task BomatCourier_ReturnsAllItExiledTogether(int seats)
    {
        // Each turn draws the card above the one its attack exiles. Not turn 1: two seats skip its draw (CR 103.8a).
        using var game = Table(seats, ["Plains", "Shock", "Plains", "Forest"]);
        var courier = (Creature)game.Place(game.Alice, "Bomat Courier");
        for (var attack = 0; attack < 2; attack++)
        {
            game.Script(game.Alice).QueueAttackers(new CombatPlan([new AttackerDeclaration(courier, game.Bob)]));
            await game.RunTurnAsync(game.Alice, 1 + (attack + 1) * seats);
        }
        game.Alice.Zones.Exile.GetCards().Should().HaveCount(2).And.OnlyContain(c => ((Card)c).IsExiledFaceDown);
        game.SetTurn(game.Alice, turn: 1 + 3 * seats);
        var returned = Watch(game, ZoneType.Hand);
        game.AddMana(game.Alice, "{R}");

        (await game.ActivateAsync(game.Alice, courier.Abilities.OfType<IActivatedAbility>().Single())).Should().BeTrue();
        await game.ResolveAsync();

        ShouldBeOneEvent(returned, 2);
        Names(game.Alice.Zones.Hand.GetCards()).Should().BeEquivalentTo("Shock", "Forest");
        Names(game.Alice.Zones.Graveyard.GetCards()).Should().BeEquivalentTo("Bomat Courier", "Plains", "Plains");
    }

    [Theory]
    [InlineData("Springbloom Druid", 2)]
    [InlineData("Springbloom Druid", 4)]
    [InlineData("Settle the Wreckage", 2)]
    [InlineData("Settle the Wreckage", 4)]
    [InlineData("Veteran Explorer", 2)]
    [InlineData("Veteran Explorer", 4)]
    public async Task TheLandsFoundEnterTogether(string card, int seats)
    {
        string[] lands = ["Shock", "Forest", "Shock", "Island"];
        using var game = Table(seats, lands, opponents: lands);
        foreach (var player in game.Players)
        {
            game.Script(player).QueueLibraryPick(found => found.First(c => c.Name == "Island"));
            game.Script(player).QueueLibraryPick(found => found.First(c => c.Name == "Forest"));
            game.Script(player).QueueYesNo(true);
        }
        var searcher = game.Alice;
        var entered = Watch(game, ZoneType.Battlefield);
        switch (card)
        {
            case "Springbloom Druid":
                game.Place(game.Alice, "Swamp");
                await game.EnterAsync(game.Alice, card);
                await game.ResolveAsync();
                game.Alice.Zones.Graveyard.GetCards().Should().ContainSingle().Which.Name.Should().Be("Swamp");
                break;
            case "Veteran Explorer":
                var explorer = game.Place(game.Alice, card);
                game.Leave(explorer, ZoneType.Graveyard);
                await game.ResolveAsync();
                break;
            default:
                searcher = game.Bob;
                foreach (var name in new[] { "Grizzly Bears", "Elvish Mystic" })
                    ((Permanent)game.Place(game.Bob, name)).ClearSummoningSickness();
                game.Script(game.Bob).QueueAttackers(all => new CombatPlan(
                    [.. all.Select(c => new AttackerDeclaration(c, game.Alice))]));
                game.Script(game.Alice).OtherTargets = _ => [game.Bob];
                var settle = game.Place(game.Alice, card, ZoneType.Hand);
                game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
                {
                    game.AddMana(game.Alice, "{2}{W}{W}");
                    return new PriorityAction.CastSpell(settle, []);
                });
                await game.RunTurnAsync(game.Bob);
                game.Bob.Zones.Exile.GetCards().Should().HaveCount(2);
                break;
        }

        foreach (var player in card == "Veteran Explorer" ? game.Players : [searcher])
        {
            var found = player.Zones.Battlefield.GetCards().Where(c => c.Name is "Island" or "Forest").Cast<Permanent>().ToList();
            Names(found).Should().BeEquivalentTo("Island", "Forest");
            found.Should().OnlyContain(land => land.IsTapped == (card != "Veteran Explorer"));
            ShouldBeOneEvent([.. entered.Where(move => move.FromZone == ZoneType.Library && ReferenceEquals(move.Card.Owner, player))], 2);
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task WakerOfWaves_TakesTheChosenCard_AndTheOtherIsPutIntoTheGraveyard(int seats)
    {
        using var game = Table(seats, ["Shock", "Forest"]);
        var waker = game.Place(game.Alice, "Waker of Waves", ZoneType.Hand);
        game.Script(game.Alice).QueueLibraryPick(found => found.Single(c => c.Name == "Forest"));

        (await game.ActivateAsync(game.Alice, waker.Abilities.OfType<IActivatedAbility>().Single())).Should().BeTrue();
        await game.ResolveAsync();

        Names(game.Alice.Zones.Hand.GetCards()).Should().Equal("Forest");
        Names(game.Alice.Zones.Graveyard.GetCards()).Should().BeEquivalentTo("Waker of Waves", "Shock");
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ValakutAwakening_PutsTheChosenCardsBackInTheirOrder_AndDrawsOneMore(int seats)
    {
        using var game = Table(seats, ["Shock", "Grizzly Bears", "Elvish Mystic"]);
        foreach (var name in new[] { "Swamp", "Plains", "Island" }) game.Place(game.Alice, name, ZoneType.Hand);
        game.Script(game.Alice).QueueChoice(hand => [.. hand.Where(c => ((ICard)c).Name is "Island" or "Swamp").Reverse()]);

        await CastAsync(game, "Valakut Awakening");

        Names(game.Alice.Zones.Hand.GetCards()).Should().BeEquivalentTo("Plains", "Shock", "Grizzly Bears", "Elvish Mystic");
        Names(game.Alice.Zones.Library.GetCards().TakeLast(2)).Should().Equal("Island", "Swamp");
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task UginEyeOfTheStorms_ExilesOnlyTheChosenCards_AndTheyAreFree(int seats)
    {
        using var game = Table(seats, ["Sol Ring", "Shock", "Ornithopter", "Mind Stone"]);
        var ugin = (Planeswalker)game.Place(game.Alice, "Ugin, Eye of the Storms");
        ugin.AddLoyalty(11);
        var script = game.Script(game.Alice);
        script.QueueLibraryPick(found => found.Single(c => c.Name == "Sol Ring"));
        script.QueueLibraryPick(found => found.Single(c => c.Name == "Ornithopter"));
        script.QueueLibraryPick(_ => null);
        var exiled = Watch(game, ZoneType.Exile);

        await LoyaltyAsync(game, ugin, -11);

        Names(script.LibraryPicksSeen[0].Candidates).Should().BeEquivalentTo("Sol Ring", "Ornithopter", "Mind Stone");
        ShouldBeOneEvent(exiled, 2);
        Names(game.Alice.Zones.Exile.GetCards()).Should().BeEquivalentTo("Sol Ring", "Ornithopter");
        script.QueueTargets([]); // the cast of a colorless spell triggers him; up to one: none
        await CastFromExileAsync(game, ugin.Name, game.Alice.Zones.Exile.GetCards().Single(c => c.Name == "Sol Ring"));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task UginEyeOfTheStorms_EachTriggerExilesItsTarget_UpToOne(int seats)
    {
        using var game = Table(seats, []);
        var bears = game.Place(game.Bob, "Grizzly Bears");
        var mystic = game.Place(game.Bob, "Elvish Mystic");
        game.Script(game.Alice).QueueTargets([bears]);
        await CastAsync(game, "Ugin, Eye of the Storms");
        bears.Zone.Should().Be(ZoneType.Exile);
        game.Script(game.Alice).QueueTargets([mystic]);
        await CastAsync(game, "Sol Ring");
        mystic.Zone.Should().Be(ZoneType.Exile);

        var last = game.Place(game.Bob, "Grizzly Bears");
        game.Script(game.Alice).QueueTargets([]);
        await CastAsync(game, "Ornithopter");
        last.Zone.Should().Be(ZoneType.Battlefield, "up to one: none was chosen");
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task UginTheSpiritDragon_MayPutNothing(int seats)
    {
        using var game = Table(seats, ["Grizzly Bears", "Forest"]);
        var ugin = (Planeswalker)game.Place(game.Alice, "Ugin, the Spirit Dragon");
        ugin.AddLoyalty(10);
        game.Script(game.Alice).QueueChoice(_ => []);

        await LoyaltyAsync(game, ugin, -10);

        game.Alice.LifeTotal.Should().Be(27);
        game.Alice.Zones.Hand.GetCards().Should().HaveCount(7);
        Names(game.Alice.Zones.Battlefield.GetCards()).Should().Equal("Ugin, the Spirit Dragon");
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task UginEyeOfTheStorms_MayFindNothing(int seats)
    {
        using var game = Table(seats, ["Sol Ring", "Shock", "Ornithopter"]);
        var ugin = (Planeswalker)game.Place(game.Alice, "Ugin, Eye of the Storms");
        ugin.AddLoyalty(11);
        game.Script(game.Alice).QueueLibraryPick(_ => null);

        await LoyaltyAsync(game, ugin, -11);

        game.Script(game.Alice).LibraryPicksSeen.Should().ContainSingle("the player is asked");
        game.Alice.Zones.Exile.GetCards().Should().BeEmpty();
        game.Alice.Zones.Library.GetCards().Should().HaveCount(23);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task UginEyeOfTheStorms_TheBotAnswers(int seats)
    {
        using var game = Table(seats, ["Sol Ring", "Shock", "Ornithopter"]);
        game.SetAgent(game.Alice, new HeuristicBotAgent());
        game.Place(game.Bob, "Grizzly Bears");
        await CastAsync(game, "Ugin, Eye of the Storms");
        var ugin = (Planeswalker)game.Alice.Zones.Battlefield.GetCards().Single(c => c.Name == "Ugin, Eye of the Storms");
        ugin.AddLoyalty(11);

        await LoyaltyAsync(game, ugin, -11);

        game.Services.Stack.Count.Should().Be(0);
        Names(game.Alice.Zones.Exile.GetCards()).Should().BeEquivalentTo("Sol Ring", "Ornithopter");
    }
}
