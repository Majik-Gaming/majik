using Majik.Core.Api.Tests.WholeCards;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Events;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

[Trait("Category", "Guard")]
[OwnCardRows("what the record of permanents that left the battlefield holds after each way of leaving")]
public sealed class BattlefieldExitLedgerInAGameTests
{
    [Theory]
    [InlineData("Path to Exile", "W", ZoneType.Exile, false, false, 0)]
    [InlineData("Lightning Bolt", "R", ZoneType.Exile, true, false, 0)]
    [InlineData("Unsummon", "U", ZoneType.Hand, false, false, 0)]
    [InlineData("Lightning Bolt", "R", ZoneType.Graveyard, false, false, 1)]
    [InlineData("Lightning Bolt", "R", ZoneType.Graveyard, false, true, 1)]
    [Validates("Spymaster's Vault", 3)]
    public async Task Vault_ConnivesForCreaturesThatReachedGraveyards(
        string removal, string mana, ZoneType destination, bool restInPeace, bool animateLand, int deaths)
    {
        using var game = new TestGame(alice: new(Deck: ["Memnite", "Mountain"]), carol: new());
        var (alice, bob, carol) = (game.Alice, game.Bob, game.Carol);
        var vault = game.Place(alice, "Spymaster's Vault");
        var recipient = (Permanent)game.Place(alice, "Grizzly Bears");
        var victim = game.Place(carol, animateLand ? "Mutavault" : "Savannah Lions");
        var spell = game.Place(alice, removal, ZoneType.Hand);

        if (restInPeace)
        {
            await game.EnterAsync(bob, "Rest in Peace");
            await game.ResolveAsync();
        }

        if (animateLand)
        {
            game.AddMana(carol, "1");
            var animate = victim.Abilities.OfType<IActivatedAbility>().Single(a => a is not IManaAbility);
            (await game.ActivateAsync(carol, animate)).Should().BeTrue();
            await game.ResolveAsync();
        }

        if (removal == "Path to Exile")
            game.Script(carol).QueueYesNo(false);
        game.AddMana(alice, mana);
        (await game.CastAsync(alice, spell, victim)).Should().BeTrue();
        await game.ResolveAsync();
        victim.Zone.Should().Be(destination);

        var draws = game.Record<CardDrawnEvent>();
        var discards = game.Record<DiscardedEvent>();
        game.AddMana(alice, "B");
        var connive = vault.Abilities.OfType<IActivatedAbility>().Single(a => a is not IManaAbility);
        (await game.ActivateAsync(alice, connive, recipient)).Should().BeTrue();
        await game.ResolveAsync();

        draws.Select(e => e.Card.Name).Should().Equal(Enumerable.Repeat("Memnite", deaths));
        discards.Select(e => e.Card.Name).Should().Equal(Enumerable.Repeat("Memnite", deaths));
        recipient.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(deaths);
    }

    [Fact]
    [Validates("Spymaster's Vault", 3)]
    public async Task Vault_CountsACreatureCopyThatDiesWhileItsAbilityIsOnTheStack()
    {
        using var game = new TestGame(alice: new(Deck: ["Memnite"]));
        var alice = game.Alice;
        var vault = game.Place(alice, "Spymaster's Vault");
        var recipient = (Permanent)game.Place(alice, "Grizzly Bears");
        var counterpart = game.Place(alice, "Cackling Counterpart", ZoneType.Hand);
        var bolt = game.Place(alice, "Lightning Bolt", ZoneType.Hand);
        var bounce = game.Place(alice, "Boomerang", ZoneType.Hand);

        game.AddMana(alice, "1UU");
        (await game.CastAsync(alice, counterpart, recipient)).Should().BeTrue();
        await game.ResolveAsync();
        var copy = alice.Zones.Battlefield.GetCards().OfType<Permanent>().Single(p => p.IsToken);
        copy.Name.Should().Be(recipient.Name);

        var draws = game.Record<CardDrawnEvent>();
        var discards = game.Record<DiscardedEvent>();
        var moves = game.Record<CardMovedEvent>();
        var connive = vault.Abilities.OfType<IActivatedAbility>().Single(a => a is not IManaAbility);
        game.AddMana(alice, "BRUU");
        (await game.ActivateAsync(alice, connive, recipient)).Should().BeTrue();
        (await game.CastAsync(alice, bolt, copy)).Should().BeTrue();
        (await game.CastAsync(alice, bounce, vault)).Should().BeTrue();
        game.Script(alice).QueueFromHand(hand => hand.Single(card => card.Name == "Memnite"));
        await game.ResolveAsync();

        vault.Zone.Should().Be(ZoneType.Hand);
        moves.Should().ContainSingle(e => e.DepartedCard == copy && e.ToZone == ZoneType.Graveyard);
        draws.Select(e => e.Card.Name).Should().Equal("Memnite");
        discards.Select(e => e.Card.Name).Should().Equal("Memnite");
        recipient.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(1);
    }

    [Theory]
    [InlineData("Lightning Bolt", "R", ZoneType.Graveyard, 1)]
    [InlineData("Path to Exile", "W", ZoneType.Exile, 0)]
    [InlineData("Unsummon", "U", ZoneType.Hand, 0)]
    public async Task StolenCreature_ExitAndDeathAreCreditedToItsLastController(
        string removal, string mana, ZoneType destination, int deaths)
    {
        using var game = new TestGame(carol: new());
        var (alice, bob, carol) = (game.Alice, game.Bob, game.Carol);
        var victim = game.Place(bob, "Savannah Lions");
        var conscripts = game.Place(alice, "Zealous Conscripts", ZoneType.Hand);
        var spell = game.Place(alice, removal, ZoneType.Hand);
        var flanker = (Permanent)game.Place(alice, "Kutzil's Flanker", ZoneType.Hand);

        game.Script(alice).QueueTargets([victim]);
        game.AddMana(alice, "4R");
        (await game.CastAsync(alice, conscripts)).Should().BeTrue();
        await game.ResolveAsync();
        victim.Controller.Should().Be(alice);

        if (removal == "Path to Exile")
            game.Script(alice).QueueYesNo(false);
        game.AddMana(alice, mana);
        (await game.CastAsync(alice, spell, victim)).Should().BeTrue();
        await game.ResolveAsync();
        victim.Zone.Should().Be(destination);

        game.Script(alice).QueueMode(0);
        game.AddMana(alice, "2W");
        (await game.CastAsync(alice, flanker)).Should().BeTrue();
        await game.ResolveAsync();

        // Revolt and Flanker count the exit even if a creature did not die.
        var turn = game.Services.TurnState;
        turn.PermanentsLeftBattlefieldThisTurn.Should().Be(1);
        turn.RevoltActive(alice).Should().BeTrue();
        turn.RevoltActive(bob).Should().BeFalse();
        turn.RevoltActive(carol).Should().BeFalse();
        flanker.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(1);

        // CR 700.4 and 603.10a: only a graveyard move is a death, credited to the last controller.
        turn.CreaturesDiedThisTurn.Should().Be(deaths);
        turn.CreaturesDiedByController(alice).Should().Be(deaths);
        turn.CreaturesDiedByController(bob).Should().Be(0);
        turn.CreaturesDiedByController(carol).Should().Be(0);
    }
}
