using System.Linq;
using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Players;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Tests.CardData.Factories;

[Trait("Color", "C")]
public class DrownyardTempleFactoryTests
{
    private readonly Player _alice = new("Alice", 20);

    private static ActivatedAbility GraveyardAbility(Land temple) =>
        temple.Abilities.OfType<ActivatedAbility>().Single();

    private void PutInGraveyard(Card card)
    {
        _alice.Zones.Graveyard.AddCard(card);
        card.SetZone(ZoneType.Graveyard);
    }

    // -----------------------------------------------------------------------
    // Identity
    // -----------------------------------------------------------------------

    [Fact]
    public void DrownyardTemple_Identity()
    {
        var land = (Land)NamedCardFactory.Create("Drownyard Temple", _alice);

        land.Name.Should().Be("Drownyard Temple");
        land.HasType(CardType.Land).Should().BeTrue();
        land.Owner.Should().BeSameAs(_alice);
        land.Controller.Should().BeSameAs(_alice);
    }

    // -----------------------------------------------------------------------
    // {T}: Add {C} mana ability (CR 605.1)
    // -----------------------------------------------------------------------

    // -----------------------------------------------------------------------
    // {3} graveyard-recursion activated ability shape (CR 602)
    // -----------------------------------------------------------------------

    // -----------------------------------------------------------------------
    // Resolution (CR 110.1 / 400.7 / 701.21 — return tapped)
    // -----------------------------------------------------------------------

    [Fact]
    public void DrownyardTemple_Resolve_NotInGraveyard_IsNoOp()
    {
        var land = (Land)NamedCardFactory.Create("Drownyard Temple", _alice);
        // On the battlefield, not in the graveyard.
        _alice.Zones.Battlefield.AddCard(land);
        land.SetZone(ZoneType.Battlefield);

        GraveyardAbility(land).Resolve();

        // Still untapped on the battlefield — the effect did nothing
        // (CR 608.2b: the source isn't in the graveyard).
        land.IsTapped.Should().BeFalse(
            "the Temple wasn't in the graveyard, so the return does nothing");
        _alice.Zones.Battlefield.GetCards().Should().ContainSingle()
            .Which.Should().BeSameAs(land);
    }
}
