using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Tests.CardData.Factories;

/// <summary>Emeria's printed characteristics, intrinsic ability shape and upkeep target request.</summary>
[Trait("Color", "W")]
public class EmeriaTheSkyRuinFactoryTests
{
    private readonly Player _alice = new("Alice", 20);

    [Fact]
    public void Emeria_IsLand_WithWhiteManaAbility_AndUpkeepTrigger()
    {
        var land = NamedCardFactory.Create("Emeria, the Sky Ruin", _alice);

        land.HasType(CardType.Land).Should().BeTrue();
        land.HasSupertype(CardSupertype.Basic).Should().BeFalse("Emeria, the Sky Ruin is not a basic land");
        land.Name.Should().Be("Emeria, the Sky Ruin");

        var manaAbilities = land.Abilities.OfType<ManaAbility>().ToList();
        manaAbilities.Should().HaveCount(1, "{T}: Add {W}");
        manaAbilities[0].ManaGenerated.White.Should().Be(1);
        manaAbilities[0].ManaGenerated.Blue.Should().Be(0);
        manaAbilities[0].ManaGenerated.Black.Should().Be(0);
        manaAbilities[0].ManaGenerated.Red.Should().Be(0);
        manaAbilities[0].ManaGenerated.Green.Should().Be(0);

        land.Abilities.OfType<TriggeredAbility>().Should().HaveCount(1, "the upkeep reanimation trigger");
    }

    [Fact]
    public void Emeria_UpkeepTrigger_HasCreatureCardTargetRequest()
    {
        var land = NamedCardFactory.Create("Emeria, the Sky Ruin", _alice);

        var upkeep = land.Abilities.OfType<TriggeredAbility>().Single();
        upkeep.TargetRequests.Should().HaveCount(1);

        var req = upkeep.TargetRequests[0];
        req.MinTargets.Should().Be(1);
        req.MaxTargets.Should().Be(1);
        req.Description.Should().Contain("creature card");
        req.Description.Should().Contain("graveyard");
        upkeep.ActiveZones.Should().Contain(ZoneType.Battlefield);
        upkeep.OptionalPrompt.Should().NotBeNull("\"you may\" is a first-class optional-trigger prompt (CR 603.5)");
    }
}
