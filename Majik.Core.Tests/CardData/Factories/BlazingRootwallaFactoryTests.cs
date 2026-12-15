using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData.Factories;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Zones;
using Majik.Core.Players;
using Xunit;
using Majik.TestSupport;

namespace Majik.Core.Tests.CardData.Factories;

/// <summary>CR 602.5b, 613.4c and 514.2: the card's printed activation and cleanup.</summary>
[Trait("Color", "R")]
public class BlazingRootwallaFactoryTests
{
    private readonly TestGame _game = new(new TestSeat(Deck: ["Forest"]));
    private Player _alice => _game.Alice;

    // -----------------------------------------------------------------------
    // Identity
    // -----------------------------------------------------------------------

    [Fact]
    public void BlazingRootwalla_Identity()
    {
        var card = (Creature)_game.Game.CreateCard(_alice, "Blazing Rootwalla");

        card.Name.Should().Be("Blazing Rootwalla");
        card.ManaCost.Should().Be("{R}");
        card.BasePower.Should().Be(1);
        card.BaseToughness.Should().Be(1);
        card.HasType(CardType.Creature).Should().BeTrue();
        card.Subtypes.Should().ContainSingle()
            .Which.Should().Be(CardSubtype.Lizard);
        card.Owner.Should().BeSameAs(_alice);
        card.Controller.Should().BeSameAs(_alice);
    }

    // -----------------------------------------------------------------------
    // {R}: +2/+0 until end of turn — ability shape
    // -----------------------------------------------------------------------

    [Fact]
    public void BlazingRootwalla_HasExactlyOnePumpAbility_CostOneRed_NoTargets()
    {
        var card = (Creature)_game.Game.CreateCard(_alice, "Blazing Rootwalla");

        var pump = card.Abilities.OfType<ActivatedAbility>().Should().ContainSingle()
            .Which;
        var cost = pump.Costs.OfType<ManaCostCost>().Single();
        cost.Cost.Red.Should().Be(1, "activation cost is exactly one red mana");
        cost.Cost.Generic.Should().Be(0, "no generic component in {R}");
        pump.TargetRequests.Should().BeNullOrEmpty(
            "the pump affects Blazing Rootwalla itself — no targets");
    }

    // -----------------------------------------------------------------------
    // {R}: +2/+0 until end of turn — resolution + expiry (CR 613.1f / 514.2)
    // -----------------------------------------------------------------------

    [Fact]
    public async Task BlazingRootwalla_ActivatingPump_GivesPlusTwoPlusZeroAndExpires()
    {
        var card = (Creature)_game.Place(_alice, "Blazing Rootwalla");
        var pump = card.Abilities.OfType<ActivatedAbility>().Single();
        _game.AddMana(_alice, "R");
        (await _game.ActivateAsync(_alice, pump)).Should().BeTrue();
        card.GetPower().Should().Be(1);
        await _game.ResolveAsync();
        card.GetPower().Should().Be(3);
        card.GetToughness().Should().Be(1);

        await _game.RunTurnAsync(_alice);
        card.GetPower().Should().Be(1);
        card.GetToughness().Should().Be(1);
    }

    [Fact]
    public async Task BlazingRootwalla_CannotActivateItsPumpInHand()
    {
        var card = (Creature)_game.Place(_alice, "Blazing Rootwalla", ZoneType.Hand);
        var pump = card.Abilities.OfType<ActivatedAbility>().Single();
        _game.AddMana(_alice, "R");
        (await _game.ActivateAsync(_alice, pump)).Should().BeFalse();
        _alice.ManaPool.Total.Should().Be(1);
    }
}
