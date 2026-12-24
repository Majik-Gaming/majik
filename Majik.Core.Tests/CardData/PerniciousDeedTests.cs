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
/// Unit tests for <see cref="PerniciousDeedFactory"/> (Apocalypse,
/// {1}{B}{G}).
///
/// Covers:
/// - Identity (name, type, mana cost, owner/controller).
/// - <see cref="NamedCardFactory"/> dispatch.
/// - Activated ability shape: {X} mana cost + sacrifice cost.
/// - Sacrificed as a cost of the activation (CR 701.21a).
/// The sweep is proved in a real game (AnnouncedXInAGameTests).
/// </summary>
public class PerniciousDeedTests
{
    private readonly Player _alice = new("Alice", 20);

    [Fact]
    public async Task Activating_SacrificesTheDeedAsACost()
    {
        // CR 602.2b, 701.21a — paid as it is activated, before anything resolves.
        using var game = new TestGame();
        var captured = game.Record<Majik.Core.Events.PermanentSacrificedEvent>();
        var deed = (Enchantment)game.Place(game.Alice, "Pernicious Deed");

        game.Script(game.Alice).QueueX(0);
        (await game.ActivateAsync(game.Alice, deed.Abilities.OfType<ActivatedAbility>().Single())).Should().BeTrue();

        captured.Should().ContainSingle().Which.SacrificingPlayer.Should().BeSameAs(game.Alice);
        game.Alice.Zones.Graveyard.GetCards().Should().Contain(deed);
    }

    // -----------------------------------------------------------------------
    // Identity + dispatch
    // -----------------------------------------------------------------------

    [Fact]
    public void PerniciousDeed_Identity()
    {
        var deed = PerniciousDeedFactory.Create(_alice);

        deed.Name.Should().Be("Pernicious Deed");
        deed.ManaCost.Should().Be("{1}{B}{G}");
        deed.HasType(CardType.Enchantment).Should().BeTrue();
        deed.Owner.Should().BeSameAs(_alice);
        deed.Controller.Should().BeSameAs(_alice);
    }

    [Fact]
    public void PerniciousDeed_DispatchesViaNamedCardFactory()
    {
        var card = NamedCardFactory.Create("Pernicious Deed", _alice);

        card.Should().BeOfType<Enchantment>("Pernicious Deed is an Enchantment");
        card.Name.Should().Be("Pernicious Deed");
        card.HasType(CardType.Enchantment).Should().BeTrue();
        card.Abilities.OfType<ActivatedAbility>().Should().HaveCount(1,
            "{X}, Sacrifice: sweep is surfaced for shape");
    }

    // -----------------------------------------------------------------------
    // Activated ability shape
    // -----------------------------------------------------------------------

    [Fact]
    public void PerniciousDeed_ActivatedAbility_HasXManaPlusSacrificeCost()
    {
        var deed = PerniciousDeedFactory.Create(_alice);

        var ability = deed.Abilities.OfType<ActivatedAbility>().Single();

        ability.Costs.OfType<ManaCostCost>().Should().ContainSingle(
            "the printed activation has a single mana cost component ({X})");

        var sac = ability.Costs.OfType<AdditionalCost>().Single();
        sac.CostType.Should().Be(AdditionalCostType.Sacrifice,
            "the second cost is sacrificing Pernicious Deed itself");
    }
}
