using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardData.Factories;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Rules;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Xunit;
using Majik.TestSupport;

namespace Majik.Core.Tests.CardData.Factories;

/// <summary>
/// Tests for Apostle's Blessing (New Phyrexia, {1}{W/P}, Instant).
///
/// Covers:
/// - Identity (name, type, cost, colour) + Phyrexian keyword marker.
/// - <see cref="NamedCardFactory"/> dispatch.
/// - <see cref="SpellDefinition"/> shape: 1..1 target.
/// The colour chosen as the spell resolves is covered in real games (ChosenColorProtectionInAGameTests).
/// </summary>
[Trait("Color", "W")]
public class ApostlesBlessingFactoryTests
{
    private readonly TestGame _game = new();
    private Player _alice => _game.Alice;

    [Fact]
    public void Identity_NameTypeCost_Instant_PhyrexianMarker()
    {
        var card = (Instant)_game.Game.CreateCard(_alice, "Apostle's Blessing");

        card.Name.Should().Be("Apostle's Blessing");
        card.ManaCost.Should().Be("{1}{W/P}", "the printed Phyrexian pip is kept and paid with {W} or 2 life (CR 107.4f, #3885)");
        card.HasType(CardType.Instant).Should().BeTrue();
        CardColors.GetColors(card).Should().Contain(ManaColor.White);
        card.Should().BeOfType<Instant>();

        card.Abilities.OfType<KeywordAbility>()
            .Any(k => k.Keyword.Equals("Phyrexian", System.StringComparison.OrdinalIgnoreCase))
            .Should().BeTrue();
    }

    [Fact]
    public void SpellDefinition_OneTargetRequest_NoX()
    {
        var def = ApostlesBlessingFactory.BuildSpellDefinition(_alice);
        def.HasVariableX.Should().BeFalse();
        def.TargetRequests.Should().HaveCount(1);
        def.TargetRequests[0].MinTargets.Should().Be(1);
        def.TargetRequests[0].MaxTargets.Should().Be(1);
    }
}
