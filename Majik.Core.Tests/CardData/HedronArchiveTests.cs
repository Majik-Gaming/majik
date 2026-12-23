using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardData.Factories;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardData;

/// <summary>
/// Unit tests for <see cref="HedronArchiveFactory"/>.
///
/// Hedron Archive — Artifact {4}.
///   "{T}: Add {C}{C}.
///    {2}, {T}, Sacrifice this artifact: Draw two cards."
///
/// Covers:
/// - Card identity (Artifact, mana cost {4}).
/// - NamedCardFactory dispatch.
/// - Mana ability shape ({T}: Add {C}{C} — two colourless).
/// - Cantrip activated ability cost shape ({2}, {T}, Sacrifice).
/// - Cantrip resolve: sacrifices Hedron Archive + draws two cards.
/// - Empty-library: no draw, still sacrifices, marks loss flag (CR 704.5b).
/// </summary>
public class HedronArchiveTests
{
    private readonly Player _alice = new("Alice", 20);

    // --------------------------------------------------------------
    // Card identity + dispatch
    // --------------------------------------------------------------

    [Fact]
    public void HedronArchive_IsArtifact_FourCost()
    {
        var archive = (Artifact)NamedCardFactory.Create("Hedron Archive", _alice);

        archive.Name.Should().Be("Hedron Archive");
        archive.HasType(CardType.Artifact).Should().BeTrue();
        archive.ManaCost.Should().Be("{4}");
        archive.Owner.Should().BeSameAs(_alice);
        archive.Controller.Should().BeSameAs(_alice);
    }

    [Fact]
    public void NamedCardFactory_Dispatches_HedronArchive()
    {
        var card = NamedCardFactory.Create("Hedron Archive", _alice);

        card.Should().BeOfType<Artifact>();
        card.Name.Should().Be("Hedron Archive");
        card.HasType(CardType.Artifact).Should().BeTrue();
        card.ManaCost.Should().Be("{4}");
    }

    // --------------------------------------------------------------
    // Ability shape
    // --------------------------------------------------------------

    [Fact]
    public void HedronArchive_HasOneManaAbility_AndOneActivatedAbility()
    {
        var archive = (Artifact)NamedCardFactory.Create("Hedron Archive", _alice);

        archive.Abilities.OfType<ManaAbility>().Should().HaveCount(1);
        archive.Abilities.OfType<ActivatedAbility>().Should().HaveCount(1);
    }

    [Fact]
    public void TapForColorless_ProducesTwoGeneric()
    {
        var archive = (Artifact)NamedCardFactory.Create("Hedron Archive", _alice);
        var ma = archive.Abilities.OfType<ManaAbility>().Single();

        // {C}{C} folds into the generic bucket via ManaCost.Parse (CR 107.4c).
        ma.ManaGenerated.TotalValue.Should().Be(2);
    }

    [Fact]
    public void DrawAbility_Has_TwoMana_Tap_AndSacrifice_NoTargets()
    {
        var archive = (Artifact)NamedCardFactory.Create("Hedron Archive", _alice);

        var draw = archive.Abilities.OfType<ActivatedAbility>().Single();

        draw.TargetRequests.Should().BeEmpty();

        draw.Costs.OfType<ManaCostCost>()
            .Should().ContainSingle(c => c.Description.Contains("2"),
                "the cantrip costs {2}");
        draw.Costs.OfType<AdditionalCost>()
            .Should().ContainSingle(c => c.CostType == AdditionalCostType.Tap,
                "the cantrip taps Hedron Archive");
        draw.Costs.OfType<AdditionalCost>()
            .Should().ContainSingle(c => c.CostType == AdditionalCostType.Sacrifice,
                "the cantrip sacrifices Hedron Archive");
    }

    // --------------------------------------------------------------
    // {2}, {T}, Sacrifice: Draw two cards
    // --------------------------------------------------------------

    [Fact]
    public async Task Activate_Cantrip_DrawsTwoCards_AndSacrificesHedronArchive()
    {
        using var game = new TestGame(alice: new TestSeat(Deck: ["Forest", "Island"]));
        var alice = game.Alice;
        var top = alice.Zones.Library.GetCards().ToList();
        var archive = (Artifact)game.Place(alice, "Hedron Archive");

        game.AddMana(alice, "CC");
        (await game.ActivateAsync(alice, archive.Abilities.OfType<ActivatedAbility>().Single(a => a.Costs.OfType<ManaCostCost>().Any())))
            .Should().BeTrue();
        archive.Zone.Should().Be(ZoneType.Graveyard, "the sacrifice is paid on activation (CR 602.2b)");
        await game.ResolveAsync();

        alice.Zones.Hand.GetCards().Should().BeEquivalentTo(top);
        alice.Zones.Library.GetCards().Should().BeEmpty();

        alice.Zones.Graveyard.GetCards().Should().Contain(archive);
        archive.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Fact]
    public async Task Activate_Cantrip_EmptyLibrary_NoDraw_StillSacrifices()
    {
        using var game = new TestGame();
        var alice = game.Alice;
        var archive = (Artifact)game.Place(alice, "Hedron Archive");

        game.AddMana(alice, "CC");
        (await game.ActivateAsync(alice, archive.Abilities.OfType<ActivatedAbility>().Single(a => a.Costs.OfType<ManaCostCost>().Any())))
            .Should().BeTrue();
        await game.ResolveAsync();

        alice.Zones.Hand.GetCards().Should().BeEmpty();
        alice.Zones.Graveyard.GetCards().Should().Contain(archive);
        archive.Zone.Should().Be(ZoneType.Graveyard);
        // CR 704.5b — a player who tried to draw from an empty library loses.
        alice.HasLost.Should().BeTrue();
    }
}
