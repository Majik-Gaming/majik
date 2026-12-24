using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Tokens;
using Majik.Core.Players;
using Majik.Core.Rules;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// "Return all [group] to their owners' hands" in real games: the group is picked as the spell resolves and moves at one time,
/// each card to its owner (CR 400.3, 608.2c), and a token ceases to exist (CR 111.7, 704.5d).
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
public sealed class ReturnGroupInAGameTests
{
    private static TestGame Table(int seats) => seats == 2 ? new TestGame() : new TestGame(carol: new(), dave: new());

    private static Permanent Put(TestGame game, Player owner, string name) => (Permanent)game.Place(owner, name);

    private static async Task CastAndResolve(TestGame game, Player caster, string name)
    {
        var card = game.Place(caster, name, ZoneType.Hand);
        game.AddMana(caster, SpellLines.Mana(EmbeddedCardRepository.Shared.GetByName(name)!.ManaCost));
        game.SetTurn(caster);
        (await game.CastAsync(caster, card)).Should().BeTrue($"{name} is cast ({CardImplementation.RefusalOf(card)?.Reason})");
        await game.ResolveAsync();
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task Evacuation_ReturnsEveryCreature_ToItsOwnersHand_AtOneTime(int seats)
    {
        using var game = Table(seats);
        var creatures = game.Players.Select(seat => Put(game, seat, "Grizzly Bears")).ToList();
        var land = Put(game, game.Alice, "Forest");
        var moves = game.Record<CardMovedEvent>();

        await CastAndResolve(game, game.Alice, "Evacuation");

        foreach (var creature in creatures)
            creature.Owner!.Zones.Hand.GetCards().Should().Contain(creature, "CR 400.3");
        land.Zone.Should().Be(ZoneType.Battlefield);
        var returned = moves.Where(e => e.FromZone == ZoneType.Battlefield).ToList();
        returned.Should().HaveCount(seats);
        returned[0].Simultaneous.Should().NotBeNull("they move at the same time");
        returned.Should().OnlyContain(e => ReferenceEquals(e.Simultaneous, returned[0].Simultaneous));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task Aetherize_ReturnsAttackers_AndNothingElse(int seats)
    {
        using var game = Table(seats);
        var attacker = game.Players[1];
        var others = game.Players.Where(p => p != game.Alice).ToList();
        var attacking = others.Select(seat => Put(game, attacker, "Grizzly Bears")).ToArray();
        var home = Put(game, game.Alice, "Grizzly Bears");
        var idle = Put(game, attacker, "Hill Giant");
        game.SetTurn(attacker);
        LiveAttack.Declare(attacker, game.Alice, attacking);
        var card = game.Place(game.Alice, "Aetherize", ZoneType.Hand);
        game.AddMana(game.Alice, "UUUU");

        (await game.CastAsync(game.Alice, card)).Should().BeTrue($"cast ({CardImplementation.RefusalOf(card)?.Reason})");
        await game.ResolveAsync();

        foreach (var creature in attacking) creature.Zone.Should().Be(ZoneType.Hand);
        home.Zone.Should().Be(ZoneType.Battlefield);
        idle.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Fact]
    public async Task ATokenInTheGroup_CeasesToExist()
    {
        using var game = new TestGame();
        var bears = Put(game, game.Bob, "Grizzly Bears");
        var token = TokenFactory.CreateCopies(bears, game.Bob, 1, game.Services.Zones).Single();

        await CastAndResolve(game, game.Alice, "Evacuation");

        // CR 111.7, 704.5d: it went to the hand and is nowhere after state-based actions.
        game.Bob.Zones.Hand.GetCards().Should().Equal(bears);
        token.Zone.Should().NotBe(ZoneType.Battlefield);
    }

    [Fact]
    public async Task HexproofShroudAndIndestructible_DoNotKeepAPermanentFromAGroup()
    {
        using var game = new TestGame();
        var kept = new[] { "Gladecover Scout", "Blurred Mongoose", "Darksteel Myr" }.Select(name => Put(game, game.Bob, name)).ToList();

        await CastAndResolve(game, game.Alice, "Evacuation");

        kept.Should().OnlyContain(creature => creature.Zone == ZoneType.Hand, "a group is not a target (CR 115.1, 702.12b)");
    }

    [Fact]
    public async Task WhatWasOnAReturnedCreature_IsLeftBehind()
    {
        using var game = new TestGame();
        var bears = Put(game, game.Bob, "Grizzly Bears");
        var pacifism = Put(game, game.Alice, "Pacifism");
        pacifism.AttachTo(bears);
        var splitter = Put(game, game.Bob, "Bonesplitter");
        splitter.AttachTo(bears);

        await CastAndResolve(game, game.Alice, "Evacuation");
        game.CheckStateBasedActions();

        pacifism.Zone.Should().Be(ZoneType.Graveyard, "CR 704.5m");
        splitter.Zone.Should().Be(ZoneType.Battlefield, "CR 704.5n");
        splitter.AttachedTo.Should().BeNull();
    }

    [Theory]
    [InlineData(2, true)]
    [InlineData(2, false)]
    [InlineData(4, true)]
    public async Task ACommanderInTheGroup_GoesWhereItsOwnerSays(int seats, bool toCommandZone)
    {
        var seat = new TestSeat(Deck: Enumerable.Repeat("Forest", 30).ToArray(), Commanders: ["Ghalta, Primal Hunger"]);
        using var game = new TestGame(seat, seat, seats > 2 ? seat : null, format: GameFormat.Commander,
            dave: seats > 3 ? seat : null);
        var commander = (Permanent)game.CommandersOf(game.Bob)[0];
        game.Place(game.Bob, commander);
        var bears = Put(game, game.Bob, "Grizzly Bears");
        game.Script(game.Bob).QueueYesNo(toCommandZone);

        await CastAndResolve(game, game.Alice, "Evacuation");

        // CR 903.9b: only the commander is redirected; the rest of the group goes to hand.
        commander.Zone.Should().Be(toCommandZone ? ZoneType.Command : ZoneType.Hand);
        bears.Zone.Should().Be(ZoneType.Hand);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    public async Task DisplacementWave_ReturnsNonlandPermanentsOfManaValueXOrLess(int x)
    {
        using var game = new TestGame();
        var free = Put(game, game.Bob, "Memnite");
        var two = Put(game, game.Bob, "Grizzly Bears");
        var four = Put(game, game.Bob, "Hill Giant");
        var land = Put(game, game.Bob, "Island");
        var wave = game.Place(game.Alice, "Displacement Wave", ZoneType.Hand);
        game.AddMana(game.Alice, "UU" + new string('C', x));
        game.Script(game.Alice).QueueX(x);
        game.SetTurn(game.Alice);
        (await game.CastAsync(game.Alice, wave)).Should().BeTrue();

        await game.ResolveAsync();

        free.Zone.Should().Be(ZoneType.Hand);
        two.Zone.Should().Be(x >= 2 ? ZoneType.Hand : ZoneType.Battlefield);
        four.Zone.Should().Be(ZoneType.Battlefield);
        land.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Theory]
    [InlineData("one blinked")]
    [InlineData("one returned first")]
    [InlineData("both returned first")]
    public async Task Undo_ReturnsWhicheverTargetsAreStillLegal(string answer)
    {
        using var game = new TestGame();
        var first = Put(game, game.Bob, "Grizzly Bears");
        var second = Put(game, game.Bob, "Hill Giant");
        var undo = game.Place(game.Alice, "Undo", ZoneType.Hand);
        game.AddMana(game.Alice, "UUC");
        game.SetTurn(game.Alice);
        game.Script(game.Alice).QueueTargets([first, second]);
        (await game.CastAsync(game.Alice, undo)).Should().BeTrue();
        var (spell, mana) = answer == "one blinked" ? ("Cloudshift", "W") : ("Unsummon", "U");
        foreach (var creature in answer == "both returned first" ? [first, second] : new[] { first })
        {
            var response = game.Place(game.Bob, spell, ZoneType.Hand);
            game.AddMana(game.Bob, mana);
            (await game.CastAsync(game.Bob, response, creature)).Should().BeTrue($"{spell} answers");
        }

        await game.ResolveAsync();

        // CR 608.2b, 400.7: a blinked creature is a new object the spell does not name.
        first.Zone.Should().Be(answer == "one blinked" ? ZoneType.Battlefield : ZoneType.Hand);
        second.Zone.Should().Be(ZoneType.Hand);
        game.Services.Stack.GetAll().Should().BeEmpty();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SealOfRemoval_AgainstWard_ReturnsOnlyIfTheWardIsPaid(bool pays)
    {
        using var game = new TestGame();
        var warded = Put(game, game.Bob, "Tolarian Terror");
        var seal = Put(game, game.Alice, "Seal of Removal");
        game.SetTurn(game.Alice);
        if (pays) game.AddMana(game.Alice, "CC");
        game.Script(game.Alice).QueueYesNo(pays);
        (await game.ActivateAsync(game.Alice, seal.Abilities.OfType<Majik.Core.Abilities.ActivatedAbility>().Single(), warded))
            .Should().BeTrue();

        await game.ResolveAsync();

        seal.Zone.Should().Be(ZoneType.Graveyard);
        warded.Zone.Should().Be(pays ? ZoneType.Hand : ZoneType.Battlefield, "CR 702.21a");
    }

    [Fact]
    public async Task APlayerWhoLeavesWithAReturnOnTheStack_TakesTheirCreatureWithThem()
    {
        using var game = Table(4);
        var bears = Put(game, game.Bob, "Grizzly Bears");
        var seal = Put(game, game.Alice, "Seal of Removal");
        game.SetTurn(game.Alice);
        (await game.ActivateAsync(game.Alice, seal.Abilities.OfType<Majik.Core.Abilities.ActivatedAbility>().Single(), bears))
            .Should().BeTrue();

        using (game.Game.EnterScope()) game.Game.Leave(game.Bob, LeaveReason.Conceded);
        await game.ResolveAsync();

        // CR 800.4a: the card left with its owner; the ability has no legal target.
        game.Bob.Zones.Hand.GetCards().Should().BeEmpty();
        game.Services.Stack.GetAll().Should().BeEmpty();
    }
}
