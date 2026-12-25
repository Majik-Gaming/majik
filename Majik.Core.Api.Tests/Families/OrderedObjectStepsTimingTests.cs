using FluentAssertions;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.CardData;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Joined steps that act on an object, when the target, the players or the table change under them (CR 608.2b,
/// 608.2c, 704.3, 800.4a).</summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[OwnCardRows("a return in response, a target gone or indestructible, a lethal step before a draw, a copy, a concession and a fork")]
public sealed class OrderedObjectStepsTimingTests
{
    private const string Wipe = "Time Wipe";

    private static TestGame NewGame(int seats)
    {
        var seat = new TestSeat(Deck: [.. Enumerable.Repeat("Plains", 10)]);
        return new TestGame(seat, seat, seats > 2 ? seat : null, dave: seats > 3 ? seat : null);
    }

    private static async Task<Card> Cast(TestGame game, string name, params object[] targets)
    {
        var card = (Card)game.Place(game.Alice, name, ZoneType.Hand);
        game.AddMana(game.Alice, "BBBBBWWWWUUUURRRR");
        if (targets.Length > 0) game.Script(game.Alice).QueueTargets(targets);
        (await game.ActAsync(game.Alice, new PriorityAction.CastSpell(card, []))).Should().BeTrue($"{name} is cast");
        return card;
    }

    private static Permanent Put(TestGame game, Player player, string name) =>
        (Permanent)game.Place(player, name, ZoneType.Battlefield);

    // CR 608.2c, 603.3b: the creature returned is gone before the others are destroyed, and its trigger waits for the spell.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TimeWipe_ReturnsFirst_ThenDestroysEveryOtherCreature(int seats)
    {
        using var game = NewGame(seats);
        var saved = Put(game, game.Alice, "Thragtusk");
        var mine = Put(game, game.Alice, "Grizzly Bears");
        var theirs = game.Players.Skip(1).Select(player => Put(game, player, "Hill Giant")).ToList();
        game.Script(game.Alice).QueueFromBattlefield(saved);
        await Cast(game, Wipe);
        await game.ResolveAsync();

        saved.Zone.Should().Be(ZoneType.Hand);
        mine.Zone.Should().Be(ZoneType.Graveyard);
        theirs.Should().OnlyContain(creature => creature.Zone == ZoneType.Graveyard);
        game.Alice.Zones.Battlefield.GetCards().Should().ContainSingle(c => c.Name == "Beast Token",
            "Thragtusk left before the sweep, so the Beast is made after the spell and lives");
    }

    // CR 608.2d, 400.3: with no creature of yours the sweep still happens; a borrowed one goes to its owner's hand.
    [Theory]
    [InlineData(2, false)]
    [InlineData(4, false)]
    [InlineData(2, true)]
    [InlineData(4, true)]
    public async Task TimeWipe_WithNoCreatureOrOnlyABorrowedOne(int seats, bool borrowed)
    {
        using var game = NewGame(seats);
        var theirs = Put(game, game.Bob, "Hill Giant");
        var taken = Put(game, game.Bob, "Grizzly Bears");
        if (borrowed) game.Services.Effects.Register(Majik.Core.Effects.ControlEffects.Gain(taken, game.Alice));
        await Cast(game, Wipe);
        await game.ResolveAsync();

        theirs.Zone.Should().Be(ZoneType.Graveyard);
        taken.Zone.Should().Be(borrowed ? ZoneType.Hand : ZoneType.Graveyard);
        if (borrowed) game.Bob.Zones.Hand.GetCards().Should().Contain(taken);
    }

    // CR 608.2b: with its only target illegal the spell does nothing, the other step included.
    [Theory]
    [InlineData("Lich's Caress", 2)]
    [InlineData("Lich's Caress", 4)]
    [InlineData("Get the Point", 4)]
    [InlineData("Gild", 4)]
    [InlineData("Voyage's End", 4)]
    [InlineData("Unsubtle Mockery", 4)]
    public async Task WithTheOnlyTargetGone_NothingHappens(string name, int seats)
    {
        using var game = NewGame(seats);
        var victim = Put(game, game.Bob, "Grizzly Bears");
        var card = await Cast(game, name, victim);
        using (game.Game.EnterScope()) game.Services.Zones.MoveCard(victim, ZoneType.Battlefield, ZoneType.Exile, game.Bob);
        var library = game.Alice.Zones.Library.GetCards().ToList();
        await game.ResolveAsync();

        game.Alice.LifeTotal.Should().Be(20);
        game.Alice.Zones.Library.GetCards().Should().Equal(library);
        game.Alice.Zones.Battlefield.GetCards().Should().BeEmpty("no token is made");
        card.Zone.Should().Be(ZoneType.Graveyard);
    }

    // CR 608.2b: with one of two targets illegal the other is still destroyed and the life lost; with both, nothing happens.
    [Theory]
    [InlineData("Reckless Spite", 1, 2)]
    [InlineData("Reckless Spite", 2, 2)]
    [InlineData("Wicked Pact", 1, 4)]
    [InlineData("Wicked Pact", 2, 4)]
    public async Task WithOneOrBothOfTwoTargetsGone(string name, int gone, int seats)
    {
        using var game = NewGame(seats);
        Permanent[] victims = [Put(game, game.Bob, "Grizzly Bears"), Put(game, game.Bob, "Hill Giant")];
        await Cast(game, name, [.. victims]);
        using (game.Game.EnterScope())
            foreach (var victim in victims.Take(gone))
                game.Services.Zones.MoveCard(victim, ZoneType.Battlefield, ZoneType.Exile, game.Bob);
        await game.ResolveAsync();

        victims[1].Zone.Should().Be(gone == 2 ? ZoneType.Exile : ZoneType.Graveyard);
        game.Alice.LifeTotal.Should().Be(gone == 2 ? 20 : 15);
    }

    // CR 115.6, 608.2b: with no target chosen the cards are drawn; with the only one chosen gone, nothing happens.
    [Theory]
    [InlineData(0, 0, 2)]
    [InlineData(2, 1, 2)]
    [InlineData(1, 1, 0)]
    public async Task UpToTwoTargets_NoneChosenOrSomeGone(int chosen, int gone, int drawn)
    {
        using var game = NewGame(2);
        Permanent[] victims = [Put(game, game.Bob, "Grizzly Bears"), Put(game, game.Bob, "Hill Giant")];
        var library = game.Alice.Zones.Library.GetCards().Count();
        game.Script(game.Alice).QueueTargets([.. victims.Take(chosen)]);
        await Cast(game, "Calamitous Tide");
        using (game.Game.EnterScope())
            foreach (var victim in victims.Take(gone))
                game.Services.Zones.MoveCard(victim, ZoneType.Battlefield, ZoneType.Exile, game.Bob);
        await game.ResolveAsync();

        (library - game.Alice.Zones.Library.GetCards().Count()).Should().Be(drawn);
        victims[1].Zone.Should().Be(chosen == 2 ? ZoneType.Hand : ZoneType.Battlefield);
    }

    // CR 702.12b, 608.2c: an indestructible target stays, and the next step is done.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AnIndestructibleTarget_Stays_AndTheLifeIsGained(int seats)
    {
        using var game = NewGame(seats);
        var victim = Put(game, game.Bob, "Darksteel Myr");
        await Cast(game, "Lich's Caress", victim);
        await game.ResolveAsync();

        victim.Zone.Should().Be(ZoneType.Battlefield);
        game.Alice.LifeTotal.Should().Be(23);
    }

    // CR 704.3, 704.5b, 704.5g: the draw from an empty library and the lethal damage are judged once, after the spell.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task LethalDamageAndAnEmptyLibrary_AreJudgedAfterTheWholeSpell(int seats)
    {
        var seat = new TestSeat(Deck: []);
        var other = new TestSeat(Deck: ["Plains"]);
        using var game = new TestGame(seat, other, seats > 2 ? other : null, dave: seats > 3 ? other : null);
        var victim = Put(game, game.Bob, "Grizzly Bears");
        var order = new List<string>();
        game.Services.EventBus.Subscribe<Majik.Core.Domain.DomainEvents.DamageDealtEvent>(_ => order.Add("damage"));
        game.Services.EventBus.Subscribe<Majik.Core.Events.PlayerLostEvent>(_ => order.Add("lost"));
        game.Services.EventBus.Subscribe<Majik.Core.Events.CardMovedEvent>(e =>
        {
            if (ReferenceEquals(e.Card, victim)) order.Add("died");
        });
        await Cast(game, "Broadside Barrage", victim);
        await game.ResolveAsync();

        order.First().Should().Be("damage");
        order.Should().Contain("lost").And.Contain("died");
    }

    // CR 707.10c: a copy does both steps for its own controller, with its own target.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACopyWithANewTarget_DoesBothSteps(int seats)
    {
        using var game = NewGame(seats);
        var first = Put(game, game.Bob, "Grizzly Bears");
        var second = Put(game, game.Alice, "Hill Giant");
        await Cast(game, "Lich's Caress", first);
        var copier = game.Place(game.Bob, "Reverberate", ZoneType.Hand);
        game.AddMana(game.Bob, "RR");
        (await game.CastAsync(game.Bob, copier, game.Services.Stack.Top!)).Should().BeTrue();
        game.Script(game.Bob).QueueYesNo(true);
        game.Script(game.Bob).QueueTargets([second]);
        await game.ResolveAsync();

        first.Zone.Should().Be(ZoneType.Graveyard);
        second.Zone.Should().Be(ZoneType.Graveyard);
        game.Alice.LifeTotal.Should().Be(23);
        game.Bob.LifeTotal.Should().Be(23);
    }

    // CR 800.4a, 608.2b: the target's controller left, so nothing happens; the caster left, so the spell leaves.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AConcession_AtFourSeats_LeavesNothingToDo(bool casterLeaves)
    {
        using var game = NewGame(4);
        var victim = Put(game, game.Bob, "Grizzly Bears");
        await Cast(game, "Lich's Caress", victim);
        (casterLeaves ? game.Alice : game.Bob).LoseLife(20);
        game.CheckStateBasedActions();
        await game.ResolveAsync();

        if (casterLeaves) victim.Zone.Should().Be(ZoneType.Battlefield);
        else game.Alice.LifeTotal.Should().Be(20);
        game.Services.Stack.GetAll().Should().BeEmpty();
    }

    // A fork taken with Time Wipe on the stack finishes both steps itself and leaves the live game alone.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AFork_FinishesBothSteps_AsTheGameDoes(int seats)
    {
        using var game = NewGame(seats);
        Put(game, game.Alice, "Grizzly Bears");
        Put(game, game.Bob, "Hill Giant");
        await Cast(game, Wipe);
        var fork = SandboxGame.From(game.Game.Players, new GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);
        using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync();
        var inFork = fork.State.PlayerFor(game.Alice);
        inFork.Zones.Hand.GetCards().Select(c => c.Name).Should().Contain("Grizzly Bears");
        game.Alice.Zones.Battlefield.GetCards().Should().ContainSingle("the live game is unchanged");

        await game.ResolveAsync();
        game.Alice.Zones.Hand.GetCards().Select(c => c.Name).Should().Contain("Grizzly Bears");
        game.Bob.Zones.Graveyard.GetCards().Select(c => c.Name).Should().Contain("Hill Giant");
    }
}
