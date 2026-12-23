using FluentAssertions;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Counters;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

/// <summary>
/// Every card the exile-and-return row and the plural "permanents" made playable, the five with a factory before included, each printed line of it, at two and
/// four seats. What must happen is written out here from the printed card, apart from the engine's readers.
/// </summary>
[OwnCardRows("each whole card's result is written by hand here, from its printed text")]
[ExpectsRefusedAnswer(typeof(Majik.Core.Decisions.ChooseTargets))] // each card is also aimed at what it may not target
public sealed class ExileReturnCardsInAGameTests
{
    private static TestGame Seats(int seats)
    {
        var seat = new TestSeat(Deck: ["Forest", "Forest", "Forest", "Forest", "Forest"]);
        return seats == 2 ? new TestGame(seat, seat) : new TestGame(seat, seat, seat, dave: seat);
    }

    private static Permanent Put(TestGame game, Player player, string name)
    {
        var card = (Permanent)game.Place(player, name, ZoneType.Battlefield);
        card.ClearSummoningSickness();
        return card;
    }

    private static async Task<Card> Cast(TestGame game, string name, string mana, params object[] targets)
    {
        var alice = game.Alice;
        var spell = game.Place(alice, name, ZoneType.Hand);
        game.AddMana(alice, mana);
        game.Script(alice).QueueTargets(targets);
        (await game.CastAsync(alice, spell)).Should().BeTrue($"{name} is cast for its mana cost");
        alice.ManaPool.IsEmpty.Should().BeTrue("the whole mana cost is paid");
        await game.ResolveAsync();
        spell.Zone.Should().Be(ZoneType.Graveyard);
        return spell;
    }

    private static async Task Flashback(TestGame game, Card spell, string cost, params object[] targets)
    {
        var alice = game.Alice;
        game.AddMana(alice, cost);
        game.Script(alice).QueueTargets(targets);
        (await game.ActAsync(alice, new PriorityAction.CastSpell(spell, [],
            AlternativeCost: new FlashbackAlternativeCost(ManaCost.Parse(cost))))).Should().BeTrue("it has flashback");
        alice.ManaPool.IsEmpty.Should().BeTrue();
        await game.ResolveAsync();
        spell.Zone.Should().Be(ZoneType.Exile, "a spell cast with flashback is exiled (CR 702.34a)");
    }

    // The spell can't be cast at this object: it is no legal target (CR 601.2c).
    private static async Task CannotTarget(TestGame game, string name, string mana, params object[] targets)
    {
        var alice = game.Alice;
        var spell = game.Place(alice, name, ZoneType.Hand);
        game.AddMana(alice, mana);
        game.Script(alice).QueueTargets(targets);
        var cast = false;
        try { cast = await game.CastAsync(alice, spell); }
        catch (InvalidOperationException) { }
        cast.Should().BeFalse($"{name} can't choose that");
        spell.Zone.Should().Be(ZoneType.Hand);
        game.Script(alice).DiscardQueuedAnswers();
        alice.EmptyManaPool();
    }

    private static async Task ToTheEndStep(TestGame game)
    {
        await game.BeginStepAsync(StepStateType.End);
        await game.ResolveAsync();
    }

    private static void IsBack(Permanent card, ObjectRef before, Player controller, int counters = 0)
    {
        card.Zone.Should().Be(ZoneType.Battlefield);
        card.Ref.Should().NotBe(before, "it is a new object (CR 400.7)");
        card.Controller.Should().BeSameAs(controller);
        card.IsTapped.Should().BeFalse();
        card.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(counters);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task Blur(int seats)
    {
        using var game = Seats(seats);
        var visionary = Put(game, game.Alice, "Elvish Visionary");
        await CannotTarget(game, "Blur", "2U", Put(game, game.Bob, "Grizzly Bears"));
        var hand = game.Alice.Zones.Hand.CardsView.Count;
        visionary.Tap();
        var before = visionary.Ref;

        await Cast(game, "Blur", "2U", visionary);

        IsBack(visionary, before, game.Alice);
        game.Alice.Zones.Hand.CardsView.Count.Should().Be(hand + 2, "Blur draws one and Elvish Visionary one");
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task Daydream(int seats)
    {
        using var game = Seats(seats);
        var bear = Put(game, game.Alice, "Grizzly Bears");
        await CannotTarget(game, "Daydream", "W", Put(game, game.Bob, "Grizzly Bears"));
        var before = bear.Ref;

        var spell = await Cast(game, "Daydream", "W", bear);
        IsBack(bear, before, game.Alice, counters: 1);

        before = bear.Ref;
        await Flashback(game, spell, "{2}{W}", bear);
        IsBack(bear, before, game.Alice, counters: 1);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task Displace(int seats)
    {
        using var game = Seats(seats);
        var (first, second) = (Put(game, game.Alice, "Elvish Visionary"), Put(game, game.Alice, "Grizzly Bears"));
        var third = Put(game, game.Alice, "Hill Giant");
        await CannotTarget(game, "Displace", "2U", first, second, third);
        await CannotTarget(game, "Displace", "2U", first, Put(game, game.Bob, "Grizzly Bears"));
        var hand = game.Alice.Zones.Hand.CardsView.Count;
        var (one, two, three) = (first.Ref, second.Ref, third.Ref);

        await Cast(game, "Displace", "2U", first, second);

        IsBack(first, one, game.Alice);
        IsBack(second, two, game.Alice);
        third.Ref.Should().Be(three);
        game.Alice.Zones.Hand.CardsView.Count.Should().Be(hand + 1);

        await Cast(game, "Displace", "2U", third);
        IsBack(third, three, game.Alice);
        await Cast(game, "Displace", "2U");
        first.Zone.Should().Be(ZoneType.Battlefield, "up to two may be none");
    }

    [Theory]
    [InlineData(2, "Mind Stone")]
    [InlineData(4, "Mind Stone")]
    [InlineData(2, "Hill Giant")]
    [InlineData(4, "Hill Giant")]
    public async Task ExplosiveGetaway(int seats, string saved)
    {
        using var game = Seats(seats);
        var target = Put(game, game.Players[^1], saved);
        var small = game.Players.Select(player => Put(game, player, "Rhox Brute")).ToList(); // 4/4
        var large = Put(game, game.Bob, "Colossal Dreadmaw"); // 6/6
        await CannotTarget(game, "Explosive Getaway", "3RW", Put(game, game.Alice, "Glorious Anthem"));
        game.Leave(game.Alice.Zones.Battlefield.CardsView.Single(c => c.Name == "Glorious Anthem"), ZoneType.Graveyard);
        var before = target.Ref;

        await Cast(game, "Explosive Getaway", "3RW", target);

        target.Zone.Should().Be(ZoneType.Exile);
        small.Should().OnlyContain(creature => creature.Zone == ZoneType.Graveyard);
        large.MarkedDamage.Should().Be(4);
        game.Players.Should().OnlyContain(player => player.LifeTotal == 20);

        await ToTheEndStep(game);
        IsBack(target, before, game.Players[^1]);
        target.MarkedDamage.Should().Be(0);
    }

    [Theory]
    [InlineData(2, "Hill Giant")]
    [InlineData(4, "Hill Giant")]
    [InlineData(2, "Mind Stone")]
    [InlineData(4, "Forest")]
    public async Task Flicker(int seats, string name)
    {
        using var game = Seats(seats);
        var target = Put(game, game.Players[^1], name);
        await Cast(game, "Raise the Alarm", "1W");
        var token = game.Alice.Zones.Battlefield.CardsView.First();
        await CannotTarget(game, "Flicker", "1W", token);
        target.Tap();
        var before = target.Ref;

        await Cast(game, "Flicker", "1W", target);

        IsBack(target, before, game.Players[^1]);
    }

    [Theory]
    [InlineData(2, "Hill Giant")]
    [InlineData(4, "Hill Giant")]
    [InlineData(2, "Glorious Anthem")]
    [InlineData(4, "Glorious Anthem")]
    public async Task FlickerOfFate(int seats, string name)
    {
        using var game = Seats(seats);
        var target = Put(game, game.Players[^1], name);
        await CannotTarget(game, "Flicker of Fate", "1W", Put(game, game.Bob, "Mind Stone"));
        var before = target.Ref;

        await Cast(game, "Flicker of Fate", "1W", target);

        IsBack(target, before, game.Players[^1]);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task IllusionistsStratagem(int seats)
    {
        using var game = Seats(seats);
        var (first, second) = (Put(game, game.Alice, "Elvish Visionary"), Put(game, game.Alice, "Elvish Visionary"));
        await CannotTarget(game, "Illusionist's Stratagem", "3U", Put(game, game.Bob, "Grizzly Bears"));
        var hand = game.Alice.Zones.Hand.CardsView.Count;
        var (one, two) = (first.Ref, second.Ref);

        await Cast(game, "Illusionist's Stratagem", "3U", first, second);

        IsBack(first, one, game.Alice);
        IsBack(second, two, game.Alice);
        game.Alice.Zones.Hand.CardsView.Count.Should().Be(hand + 3, "one for the spell and one for each Visionary");

        await Cast(game, "Illusionist's Stratagem", "3U");
        game.Alice.Zones.Hand.CardsView.Count.Should().Be(hand + 4, "with no target it still draws");
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task Liberate(int seats)
    {
        using var game = Seats(seats);
        var visionary = Put(game, game.Alice, "Elvish Visionary");
        await CannotTarget(game, "Liberate", "1W", Put(game, game.Bob, "Grizzly Bears"));
        var hand = game.Alice.Zones.Hand.CardsView.Count;
        var before = visionary.Ref;

        await Cast(game, "Liberate", "1W", visionary);
        visionary.Zone.Should().Be(ZoneType.Exile);

        await ToTheEndStep(game);
        IsBack(visionary, before, game.Alice);
        game.Alice.Zones.Hand.CardsView.Count.Should().Be(hand + 1);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task MomentaryBlink(int seats)
    {
        using var game = Seats(seats);
        var visionary = Put(game, game.Alice, "Elvish Visionary");
        await CannotTarget(game, "Momentary Blink", "1W", Put(game, game.Bob, "Grizzly Bears"));
        var hand = game.Alice.Zones.Hand.CardsView.Count;
        var before = visionary.Ref;

        var spell = await Cast(game, "Momentary Blink", "1W", visionary);
        IsBack(visionary, before, game.Alice);
        game.Alice.Zones.Hand.CardsView.Count.Should().Be(hand + 1);

        before = visionary.Ref;
        await Flashback(game, spell, "{3}{U}", visionary);
        IsBack(visionary, before, game.Alice);
        game.Alice.Zones.Hand.CardsView.Count.Should().Be(hand + 2);
    }

    [Theory]
    [InlineData("Planar Incision", 2, "Hill Giant")]
    [InlineData("Planar Incision", 4, "Hill Giant")]
    [InlineData("Planar Incision", 2, "Mind Stone")]
    [InlineData("Planar Incision", 4, "Mind Stone")]
    [InlineData("Spaceshift", 2, "Hill Giant")]
    [InlineData("Spaceshift", 4, "Hill Giant")]
    [InlineData("Spaceshift", 2, "Mind Stone")]
    [InlineData("Spaceshift", 4, "Mind Stone")]
    public async Task PlanarIncisionAndSpaceshift(string name, int seats, string permanent)
    {
        using var game = Seats(seats);
        var target = Put(game, game.Players[^1], permanent);
        await CannotTarget(game, name, "1U", Put(game, game.Bob, "Glorious Anthem"));
        var before = target.Ref;

        await Cast(game, name, "1U", target);

        IsBack(target, before, game.Players[^1], counters: 1);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TemporalTribulation(int seats)
    {
        using var game = Seats(seats);
        var (land, bear) = (Put(game, game.Alice, "Plains"), Put(game, game.Alice, "Grizzly Bears"));
        await CannotTarget(game, "Temporal Tribulation", "2U", land);
        await CannotTarget(game, "Temporal Tribulation", "2U", land, Put(game, game.Bob, "Grizzly Bears"));
        var (one, two) = (land.Ref, bear.Ref);

        var spell = await Cast(game, "Temporal Tribulation", "2U", land, bear);
        new[] { land.Zone, bear.Zone }.Should().OnlyContain(zone => zone == ZoneType.Exile);
        await ToTheEndStep(game);
        IsBack(land, one, game.Alice);
        IsBack(bear, two, game.Alice);

        (one, two) = (land.Ref, bear.Ref);
        await Flashback(game, spell, "{5}{U}", land, bear);
        new[] { land.Zone, bear.Zone }.Should().OnlyContain(zone => zone == ZoneType.Exile);
        await ToTheEndStep(game);
        IsBack(land, one, game.Alice);
        IsBack(bear, two, game.Alice);
    }

    [Theory]
    [InlineData(2, "1W")]
    [InlineData(4, "1U")]
    public async Task TurnToMist(int seats, string mana)
    {
        using var game = Seats(seats);
        var target = Put(game, game.Players[^1], "Hill Giant");
        await CannotTarget(game, "Turn to Mist", mana, Put(game, game.Bob, "Mind Stone"));
        var before = target.Ref;

        await Cast(game, "Turn to Mist", mana, target);
        target.Zone.Should().Be(ZoneType.Exile);

        await ToTheEndStep(game);
        IsBack(target, before, game.Players[^1]);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AcrobaticManeuver(int seats)
    {
        using var game = Seats(seats);
        var visionary = Put(game, game.Alice, "Elvish Visionary");
        await CannotTarget(game, "Acrobatic Maneuver", "2W", Put(game, game.Bob, "Grizzly Bears"));
        var hand = game.Alice.Zones.Hand.CardsView.Count;
        var before = visionary.Ref;

        await Cast(game, "Acrobatic Maneuver", "2W", visionary);

        IsBack(visionary, before, game.Alice);
        game.Alice.Zones.Hand.CardsView.Count.Should().Be(hand + 2);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task Cloudshift(int seats)
    {
        using var game = Seats(seats);
        var visionary = Put(game, game.Alice, "Elvish Visionary");
        var stolen = Families.ScenarioKit.Steal(game, game.Players[^1], game.Alice, "Hill Giant");
        await CannotTarget(game, "Cloudshift", "W", Put(game, game.Bob, "Grizzly Bears"));
        var hand = game.Alice.Zones.Hand.CardsView.Count;
        var (one, two) = (visionary.Ref, stolen.Ref);

        await Cast(game, "Cloudshift", "W", visionary);
        IsBack(visionary, one, game.Alice);
        game.Alice.Zones.Hand.CardsView.Count.Should().Be(hand + 1);

        await Cast(game, "Cloudshift", "W", stolen);
        IsBack(stolen, two, game.Alice);
        stolen.Owner.Should().BeSameAs(game.Players[^1]);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task EerieInterlude(int seats)
    {
        using var game = Seats(seats);
        var mine = Enumerable.Range(0, 3).Select(_ => Put(game, game.Alice, "Elvish Visionary")).ToList();
        var stays = Put(game, game.Alice, "Hill Giant");
        await CannotTarget(game, "Eerie Interlude", "2W", mine[0], Put(game, game.Bob, "Grizzly Bears"));
        var hand = game.Alice.Zones.Hand.CardsView.Count;
        var before = mine.Select(card => card.Ref).ToList();

        await Cast(game, "Eerie Interlude", "2W", [.. mine]);
        mine.Should().OnlyContain(card => card.Zone == ZoneType.Exile);
        stays.Zone.Should().Be(ZoneType.Battlefield);

        await ToTheEndStep(game);
        for (var i = 0; i < mine.Count; i++) IsBack(mine[i], before[i], game.Alice);
        game.Alice.Zones.Hand.CardsView.Count.Should().Be(hand + 3);

        await Cast(game, "Eerie Interlude", "2W");
        stays.Zone.Should().Be(ZoneType.Battlefield, "any number may be none");
    }

    [Theory]
    [InlineData("Long Road Home", 2)]
    [InlineData("Long Road Home", 4)]
    [InlineData("Otherworldly Journey", 2)]
    [InlineData("Otherworldly Journey", 4)]
    public async Task LongRoadHomeAndOtherworldlyJourney(string name, int seats)
    {
        using var game = Seats(seats);
        var target = Put(game, game.Players[^1], "Hill Giant");
        await CannotTarget(game, name, "1W", Put(game, game.Bob, "Mind Stone"));
        var before = target.Ref;

        await Cast(game, name, "1W", target);
        target.Zone.Should().Be(ZoneType.Exile);

        await ToTheEndStep(game);
        IsBack(target, before, game.Players[^1], counters: 1);
    }

    // CR 701.8a, 702.12b, 608.2b: the three are destroyed together, an indestructible one stays, and one that is gone
    // is left alone.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ViolentUltimatum(int seats)
    {
        using var game = Seats(seats);
        var last = game.Players[^1];
        var (land, creature, anthem) = (Put(game, last, "Forest"), Put(game, game.Bob, "Hill Giant"), Put(game, game.Alice, "Glorious Anthem"));
        var (stays, stone) = (Put(game, last, "Darksteel Citadel"), Put(game, game.Bob, "Mind Stone"));
        await CannotTarget(game, "Violent Ultimatum", "BBRRRGG", land, creature);

        await Cast(game, "Violent Ultimatum", "BBRRRGG", land, creature, anthem);
        new[] { land.Zone, creature.Zone, anthem.Zone }.Should().OnlyContain(zone => zone == ZoneType.Graveyard);
        new[] { stays.Zone, stone.Zone }.Should().OnlyContain(zone => zone == ZoneType.Battlefield);

        var gone = Put(game, game.Bob, "Grizzly Bears");
        var spell = game.Place(game.Alice, "Violent Ultimatum", ZoneType.Hand);
        game.AddMana(game.Alice, "BBRRRGG");
        game.Script(game.Alice).QueueTargets([stays, stone, gone]);
        (await game.CastAsync(game.Alice, spell)).Should().BeTrue();
        game.Leave(gone, ZoneType.Hand);
        await game.ResolveAsync();
        stays.Zone.Should().Be(ZoneType.Battlefield);
        stone.Zone.Should().Be(ZoneType.Graveyard);
        gone.Zone.Should().Be(ZoneType.Hand);
    }
}
