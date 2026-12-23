using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardData.Factories;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Players;
using Majik.Core.Zones;
using Xunit;
using Majik.TestSupport;

namespace Majik.Core.Tests.CardData;

/// <summary>
/// Unit tests for <see cref="MindStoneFactory"/>.
///
/// Mind Stone — Artifact {2}.
///   "{T}: Add {C}.
///    {1}, {T}, Sacrifice Mind Stone: Draw a card."
///
/// Covers:
/// - Card identity (Artifact, mana cost {2}).
/// - NamedCardFactory dispatch.
/// - Mana ability shape ({T}: Add {C}).
/// - Cantrip activated ability cost shape ({1}, {T}, Sacrifice).
/// - Cantrip resolve: sacrifices Mind Stone + draws one card.
/// - Empty-library: no draw, still sacrifices, marks loss flag (CR 704.5b).
/// </summary>
public class MindStoneTests
{
    private readonly Player _alice = new("Alice", 20);

    // --------------------------------------------------------------
    // Card identity + dispatch
    // --------------------------------------------------------------

    [Fact]
    public void MindStone_IsArtifact_TwoCost()
    {
        var stone = (Artifact)NamedCardFactory.Create("Mind Stone", _alice);

        stone.Name.Should().Be("Mind Stone");
        stone.HasType(CardType.Artifact).Should().BeTrue();
        stone.ManaCost.Should().Be("{2}");
        stone.Owner.Should().BeSameAs(_alice);
        stone.Controller.Should().BeSameAs(_alice);
    }

    [Fact]
    public void NamedCardFactory_Dispatches_MindStone()
    {
        var card = NamedCardFactory.Create("Mind Stone", _alice);

        card.Should().BeOfType<Artifact>();
        card.Name.Should().Be("Mind Stone");
        card.HasType(CardType.Artifact).Should().BeTrue();
        card.ManaCost.Should().Be("{2}");
    }

    [Fact]
    public async Task SacSelf_OnProdPath_PublishesPermanentSacrificedEvent()
    {
        // The {1},{T},Sac draw ability's self-sacrifice is a cost (CR 602.2b, 601.2h): paying it
        // publishes one PermanentSacrificedEvent (CR 701.21a), crediting the player who paid.
        using var game = new TestGame();
        var alice = game.Alice;
        var captured = game.Record<Majik.Core.Events.PermanentSacrificedEvent>();

        var stone = (Artifact)game.Place(alice, "Mind Stone");

        game.AddMana(alice, "C");
        (await game.ActivateAsync(alice, stone.Abilities.OfType<ActivatedAbility>().Single(a => a.Costs.OfType<ManaCostCost>().Any())))
            .Should().BeTrue();

        captured.Should().ContainSingle()
            .Which.SacrificingPlayer.Should().BeSameAs(alice);
        alice.Zones.Graveyard.GetCards().Should().Contain(stone);
    }

    // --------------------------------------------------------------
    // Ability shape
    // --------------------------------------------------------------

    [Fact]
    public void MindStone_HasOneManaAbility_AndOneActivatedAbility()
    {
        var stone = (Artifact)NamedCardFactory.Create("Mind Stone", _alice);

        stone.Abilities.OfType<ManaAbility>().Should().HaveCount(1);
        stone.Abilities.OfType<ActivatedAbility>().Should().HaveCount(1);
    }

    [Fact]
    public void TapForColorless_ProducesOneGeneric()
    {
        var stone = (Artifact)NamedCardFactory.Create("Mind Stone", _alice);
        var ma = stone.Abilities.OfType<ManaAbility>().Single();

        // {C} folds into the generic bucket via ManaCost.Parse (CR 107.4c).
        ma.ManaGenerated.TotalValue.Should().Be(1);
    }

    [Fact]
    public void DrawAbility_Has_OneMana_Tap_AndSacrifice_NoTargets()
    {
        var stone = (Artifact)NamedCardFactory.Create("Mind Stone", _alice);

        var draw = stone.Abilities.OfType<ActivatedAbility>().Single();

        draw.TargetRequests.Should().BeEmpty();

        draw.Costs.OfType<ManaCostCost>()
            .Should().ContainSingle(c => c.Description.Contains("1"),
                "the cantrip costs {1}");
        draw.Costs.OfType<AdditionalCost>()
            .Should().ContainSingle(c => c.CostType == AdditionalCostType.Tap,
                "the cantrip taps Mind Stone");
        draw.Costs.OfType<AdditionalCost>()
            .Should().ContainSingle(c => c.CostType == AdditionalCostType.Sacrifice,
                "the cantrip sacrifices Mind Stone");
    }

    // --------------------------------------------------------------
    // {1}, {T}, Sacrifice: Draw a card
    // --------------------------------------------------------------

    [Fact]
    public async Task Activate_Cantrip_DrawsACard_AndSacrificesMindStone()
    {
        using var game = new TestGame(alice: new TestSeat(Deck: ["Forest"]));
        var alice = game.Alice;
        var top = alice.Zones.Library.GetCards().Single();
        var stone = (Artifact)game.Place(alice, "Mind Stone");

        game.AddMana(alice, "C");
        (await game.ActivateAsync(alice, stone.Abilities.OfType<ActivatedAbility>().Single(a => a.Costs.OfType<ManaCostCost>().Any())))
            .Should().BeTrue();
        stone.Zone.Should().Be(ZoneType.Graveyard, "the sacrifice is paid on activation (CR 602.2b)");
        await game.ResolveAsync();

        alice.Zones.Hand.GetCards().Should().Equal(top);
        alice.Zones.Library.GetCards().Should().NotContain(top);
        top.Zone.Should().Be(ZoneType.Hand);

        alice.Zones.Graveyard.GetCards().Should().Contain(stone);
        stone.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Fact]
    public async Task Activate_Cantrip_EmptyLibrary_NoDraw_StillSacrifices()
    {
        using var game = new TestGame();
        var alice = game.Alice;
        var stone = (Artifact)game.Place(alice, "Mind Stone");

        game.AddMana(alice, "C");
        (await game.ActivateAsync(alice, stone.Abilities.OfType<ActivatedAbility>().Single(a => a.Costs.OfType<ManaCostCost>().Any())))
            .Should().BeTrue();
        await game.ResolveAsync();

        alice.Zones.Hand.GetCards().Should().BeEmpty();
        alice.Zones.Graveyard.GetCards().Should().Contain(stone);
        stone.Zone.Should().Be(ZoneType.Graveyard);
        // CR 704.5b — a player who tried to draw from an empty library loses.
        alice.HasLost.Should().BeTrue();
    }
}
