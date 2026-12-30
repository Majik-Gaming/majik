using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Xunit;

namespace Majik.Core.Tests.CardData.Factories;

/// <summary>
/// Dwarven Mine's characteristics and intrinsic red mana (CR 305.6).
/// </summary>
[Trait("Color", "R")]
public class DwarvenMineFactoryTests
{
    private readonly Player _alice = new("Alice", 20);

    [Fact]
    public void Create_Identity_IsNonbasicMountainLand_NoManaCost()
    {
        var mine = NamedCardFactory.Create("Dwarven Mine", _alice);

        mine.Name.Should().Be("Dwarven Mine");
        mine.HasType(CardType.Land).Should().BeTrue();
        mine.HasSubtype(CardSubtype.Mountain).Should().BeTrue(
            "Dwarven Mine's type line is 'Land — Mountain'");
        mine.HasSupertype(CardSupertype.Basic).Should().BeFalse(
            "Dwarven Mine is nonbasic");
        mine.HasSupertype(CardSupertype.Legendary).Should().BeFalse();
    }

    [Fact]
    public void Create_HasSingleRedManaAbility()
    {
        var mine = NamedCardFactory.Create("Dwarven Mine", _alice);
        var mana = mine.Abilities.OfType<ManaAbility>().ToList();

        mana.Should().HaveCount(1, "Dwarven Mine taps for {R} (intrinsic Mountain mana ability)");
        mana[0].ManaGenerated.Red.Should().Be(1);
    }
}
