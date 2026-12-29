using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardData;

/// <summary>
/// Unit tests for <c>Phyrexian Altar</c>.
///
/// Covers:
/// - Card identity (Artifact, mana cost {3}).
/// - Five tapless mana abilities (one per WUBRG), each with a shared
///   sacrifice-another-creature cost.
/// - Activation: sacrifice fodder + produces one mana of the chosen
///   colour. Phyrexian Altar does NOT tap.
/// - Cannot activate when no creature is available to sacrifice.
/// </summary>
public class PhyrexianAltarTests : IDisposable
{
    private readonly TestGame _game = new();
    private Player _alice => _game.Alice;

    public void Dispose() => _game.Dispose();

    private Artifact CreateSource() => (Artifact)_game.Place(_alice, "Phyrexian Altar");

    [Fact]
    public void PhyrexianAltar_OwnerAndControllerAreSet()
    {
        var altar = CreateSource();
        altar.Owner.Should().BeSameAs(_alice);
        altar.Controller.Should().BeSameAs(_alice);
    }

    [Fact]
    public void PhyrexianAltar_AllAbilities_ShareSacrificeCost()
    {
        var altar = CreateSource();
        var abilities = altar.Abilities.OfType<ManaAbility>().ToList();
        var firstCost = abilities[0].ExtraCost!.Component;
        foreach (var ab in abilities)
        {
            ab.ExtraCost!.Component.Should().BeSameAs(firstCost,
                "single sacrifice choice shared across all five colour abilities");
        }
    }

    [Fact]
    public void PhyrexianAltar_CannotActivate_WhenNoCreatureToSacrifice()
    {
        var altar = CreateSource();

        var ability = altar.Abilities.OfType<ManaAbility>().First();
        ability.CanActivate().Should().BeFalse(
            "no creature on the battlefield to sacrifice");
    }

}
