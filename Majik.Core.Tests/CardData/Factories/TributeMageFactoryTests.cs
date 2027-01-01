using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardData.Factories;

/// <summary>
/// Unit tests for Tribute Mage (Modern Horizons).
///
/// Sibling of TrinketMage (MV ≤ 1); Tribute Mage tutors an artifact
/// with mana value EXACTLY 2.
///
/// Covers:
/// - Identity (name, type, P/T, subtypes, mana cost, owner/controller).
/// - <see cref="NamedCardFactory"/> dispatch.
/// - ETB tutor: pulls a mana-value-2 artifact (Sword of the Meek) from
///   library → hand.
/// - ETB tutor: ignores mana-value-1 + mana-value-3 artifacts (strict
///   "== 2" predicate).
/// - ETB tutor: no eligible artifact → no-op.
/// - ETB tutor: no artifacts in library → no-op.
/// </summary>
[Trait("Color", "U")]
public class TributeMageTests
{
    private readonly Player _alice = new("Alice", 20);

    // -----------------------------------------------------------------------
    // Identity
    // -----------------------------------------------------------------------

    [Fact]
    public void TributeMage_Identity()
    {
        var c = (Creature)NamedCardFactory.Create("Tribute Mage", _alice);

        c.Name.Should().Be("Tribute Mage");
        c.HasType(CardType.Creature).Should().BeTrue();
        c.Power.Should().Be(2);
        c.Toughness.Should().Be(2);
        c.HasSubtype(CardSubtype.Human).Should().BeTrue("Tribute Mage is a Human");
        c.HasSubtype(CardSubtype.Wizard).Should().BeTrue("Tribute Mage is a Wizard");
        c.ManaCost.Should().Be("{2}{U}");
        c.Owner.Should().BeSameAs(_alice);
        c.Controller.Should().BeSameAs(_alice);
    }
    // -----------------------------------------------------------------------
    // ETB tutor — happy path
    // -----------------------------------------------------------------------

    [Fact]
    public async Task TributeMage_EtbTrigger_PullsManaValueTwoArtifact_FromLibraryToHand()
    {
        using var game = new TestGame();
        var alice = game.Alice;

        // Seed library: a non-artifact (filter check) + a mana-value-2
        // artifact (Sword of the Meek-style).
        var bait = new Card("Random Card", "");
        game.Place(alice, bait, ZoneType.Library);

        var sword = new Artifact("Sword of the Meek", "2",
            subtypes: new[] { CardSubtype.Equipment });
        game.Place(alice, sword, ZoneType.Library);

        game.Script(alice).QueueLibraryPick(cards => Assert.Single(cards, card => card == sword));
        game.Script(alice).QueueYesNo(true);
        await game.EnterAsync(alice, "Tribute Mage");
        await game.ResolveAsync();

        sword.Zone.Should().Be(ZoneType.Hand,
            "ETB tutor pulled the mana-value-2 artifact to hand (CR 701.19a)");
        alice.Zones.Hand.GetCards().Should().Contain(sword);
        alice.Zones.Library.GetCards().Should().NotContain(sword);
        bait.Zone.Should().Be(ZoneType.Library,
            "the non-artifact card stays in the library (predicate-filtered)");
    }

    // -----------------------------------------------------------------------
    // ETB tutor — strict MV gate
    // -----------------------------------------------------------------------

    [Fact]
    public async Task TributeMage_EtbTrigger_IgnoresWrongManaValueArtifacts()
    {
        using var game = new TestGame();
        var alice = game.Alice;

        // mv-1 artifact — not eligible (Tribute Mage is strictly MV == 2).
        var trinket = new Artifact("One-Cost Trinket", "1");
        game.Place(alice, trinket, ZoneType.Library);

        // mv-3 artifact — not eligible.
        var big = new Artifact("Three-Cost Artifact", "3");
        game.Place(alice, big, ZoneType.Library);

        game.Script(alice).QueueYesNo(true);
        await game.EnterAsync(alice, "Tribute Mage");
        await game.ResolveAsync();
        trinket.Zone.Should().Be(ZoneType.Library,
            "mv-1 artifact stays in library (Tribute Mage is MV == 2)");
        big.Zone.Should().Be(ZoneType.Library,
            "mv-3 artifact stays in library (Tribute Mage is MV == 2)");
        alice.Zones.Hand.GetCards().Should().BeEmpty(
            "no eligible artifact = nothing was tutored to hand");
    }

    [Fact]
    public async Task TributeMage_EtbTrigger_NoArtifactsInLibrary_IsNoOp()
    {
        using var game = new TestGame();
        var alice = game.Alice;

        var unrelated = new Card("Random Card", "");
        game.Place(alice, unrelated, ZoneType.Library);

        game.Script(alice).QueueYesNo(true);
        await game.EnterAsync(alice, "Tribute Mage");
        await game.ResolveAsync();
        unrelated.Zone.Should().Be(ZoneType.Library);
        alice.Zones.Hand.GetCards().Should().BeEmpty();
    }
}
