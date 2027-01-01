using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardData;

/// <summary>
/// Tests for Goblin Matron (Urza's Legacy, {2}{R}).
///
/// Covers:
///   - Card identity (name, mana cost, P/T, Goblin subtype, owner/controller).
///   - <see cref="NamedCardFactory"/> dispatch.
///   - ETB trigger shape (active on battlefield only).
///   - ETB tutor happy path: a Goblin in library is moved to hand and
///     the predicate filters out non-Goblins.
///   - ETB tutor no-op when the library has no Goblins.
///   - ETB tutor agent decline (returns null) is a legal no-op (CR 701.19a).
/// </summary>
[Collection(nameof(StaticRegistryCollection))]
public class GoblinMatronTests
{
    private readonly Player _alice = new("Alice", 20);

    // -----------------------------------------------------------------------
    // Identity
    // -----------------------------------------------------------------------

    [Fact]
    public void GoblinMatron_Is_GoblinCreature_1_1_At_2R()
    {
        var matron = (Creature)NamedCardFactory.Create("Goblin Matron", _alice);

        matron.Name.Should().Be("Goblin Matron");
        matron.ManaCost.Should().Be("{2}{R}");
        matron.HasType(CardType.Creature).Should().BeTrue();
        matron.HasSubtype(CardSubtype.Goblin).Should().BeTrue();
        matron.BasePower.Should().Be(1);
        matron.BaseToughness.Should().Be(1);
        matron.Owner.Should().BeSameAs(_alice);
        matron.Controller.Should().BeSameAs(_alice);
    }

    [Fact]
    public void NamedCardFactory_Dispatches_GoblinMatron()
    {
        var card = NamedCardFactory.Create("Goblin Matron", _alice);

        card.Should().BeOfType<Creature>();
        card.Name.Should().Be("Goblin Matron");
        card.ManaCost.Should().Be("{2}{R}");
        card.HasSubtype(CardSubtype.Goblin).Should().BeTrue();
        ((Creature)card).BasePower.Should().Be(1);
        ((Creature)card).BaseToughness.Should().Be(1);
        card.Abilities.OfType<TriggeredAbility>().Should().HaveCount(1,
            "ETB tutor trigger is wired");
    }

    // -----------------------------------------------------------------------
    // ETB trigger structure
    // -----------------------------------------------------------------------

    [Fact]
    public void GoblinMatron_HasEtbTrigger_ActiveOnBattlefieldOnly()
    {
        var matron = (Creature)NamedCardFactory.Create("Goblin Matron", _alice);

        var triggers = matron.Abilities.OfType<TriggeredAbility>().ToList();
        triggers.Should().HaveCount(1);

        var trigger = triggers[0];
        trigger.ActiveZones.Should().Contain(ZoneType.Battlefield);
        trigger.ActiveZones.Should().NotContain(ZoneType.Hand);
        trigger.ActiveZones.Should().NotContain(ZoneType.Library);
        trigger.ActiveZones.Should().NotContain(ZoneType.Graveyard);
    }

    // -----------------------------------------------------------------------
    // ETB tutor — happy path
    // -----------------------------------------------------------------------

    [Fact]
    public async Task GoblinMatron_Etb_TutorsGoblinFromLibraryToHand()
    {
        using var game = new TestGame();
        var alice = game.Alice;

        // Seed library: a non-Goblin first, then a Goblin, so we can verify
        // the subtype predicate filters out the non-Goblin.
        var bait = new Card("Random Card", "");
        game.Place(alice, bait, ZoneType.Library);

        var goblinGuide = new Creature(
            name: "Goblin Guide",
            manaCost: "{R}",
            power: 2,
            toughness: 2,
            subtypes: new[] { CardSubtype.Goblin });
        game.Place(alice, goblinGuide, ZoneType.Library);

        game.Script(alice).QueueLibraryPick(cards => Assert.Single(cards, card => card == goblinGuide));
        game.Script(alice).QueueYesNo(true);
        await game.EnterAsync(alice, "Goblin Matron");
        await game.ResolveAsync();

        goblinGuide.Zone.Should().Be(ZoneType.Hand,
            "ETB tutor pulled the Goblin to hand (CR 701.19a)");
        alice.Zones.Hand.GetCards().Should().Contain(goblinGuide);
        alice.Zones.Library.GetCards().Should().NotContain(goblinGuide);
        bait.Zone.Should().Be(ZoneType.Library,
            "the non-Goblin card stays in the library (subtype-filtered)");
    }

    // -----------------------------------------------------------------------
    // ETB tutor — no Goblins in library
    // -----------------------------------------------------------------------

    [Fact]
    public async Task GoblinMatron_Etb_NoGoblinsInLibrary_IsNoOp()
    {
        using var game = new TestGame();
        var alice = game.Alice;

        // Seed library with a non-Goblin creature so we know it isn't
        // accidentally picked up by a too-loose predicate.
        var bear = new Creature("Grizzly Bears", "{1}{G}", 2, 2,
            subtypes: new[] { CardSubtype.Bear });
        game.Place(alice, bear, ZoneType.Library);

        game.Script(alice).QueueYesNo(true);
        await game.EnterAsync(alice, "Goblin Matron");
        await game.ResolveAsync();
        bear.Zone.Should().Be(ZoneType.Library,
            "a non-Goblin creature must not be tutored");
        alice.Zones.Hand.GetCards().Should().BeEmpty();
    }

    // -----------------------------------------------------------------------
    // ETB tutor — agent decline path (CR 701.19a — "you may")
    //
    // A qualified search can find nothing in a hidden zone (CR 701.23b).
    // -----------------------------------------------------------------------

    [Fact]
    public async Task GoblinMatron_Etb_AgentDeclines_GoblinStaysInLibrary()
    {
        using var game = new TestGame();
        var alice = game.Alice;

        var goblinGuide = new Creature(
            name: "Goblin Guide",
            manaCost: "{R}",
            power: 2,
            toughness: 2,
            subtypes: new[] { CardSubtype.Goblin });
        game.Place(alice, goblinGuide, ZoneType.Library);

        game.Script(alice).QueueLibraryPick(cards =>
        {
            cards.Should().ContainSingle().Which.Should().BeSameAs(goblinGuide);
            return null;
        });

        game.Script(alice).QueueYesNo(true);
        await game.EnterAsync(alice, "Goblin Matron");
        await game.ResolveAsync();

        goblinGuide.Zone.Should().Be(ZoneType.Library);
        alice.Zones.Hand.CardsView.Should().BeEmpty();
    }
}
