using System.Linq;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Xunit;

namespace Majik.Core.Tests.CardData.Factories;

/// <summary>
/// Unit tests for Llanowar Loamspeaker (Dominaria United,
/// {1}{G}), as built by <see cref="NamedCardFactory"/>.
///
/// Creature — Elf Druid 1/3. Oracle text:
///   "{T}: Add one mana of any color.
///    {T}: Target land you control becomes a 3/3 Elemental creature with haste
///    until end of turn. It's still a land. Activate only as a sorcery."
/// </summary>
[Trait("Color", "G")]
public class LlanowarLoamspeakerFactoryTests
{
    private readonly Player _alice = new("Alice", 20);

    [Fact]
    public void Identity()
    {
        var loamspeaker = (Creature)NamedCardFactory.Create("Llanowar Loamspeaker", _alice);

        loamspeaker.Name.Should().Be("Llanowar Loamspeaker");
        loamspeaker.ManaCost.Should().Be("{1}{G}");
        loamspeaker.HasType(CardType.Creature).Should().BeTrue();
        loamspeaker.HasSubtype(CardSubtype.Elf).Should().BeTrue();
        loamspeaker.HasSubtype(CardSubtype.Druid).Should().BeTrue();
        loamspeaker.BasePower.Should().Be(1);
        loamspeaker.BaseToughness.Should().Be(3);
        loamspeaker.Owner.Should().BeSameAs(_alice);
        loamspeaker.Controller.Should().BeSameAs(_alice);
    }

    [Fact]
    public void HasFiveColorManaAbility_OnePerWubrg()
    {
        var loamspeaker = (Creature)NamedCardFactory.Create("Llanowar Loamspeaker", _alice);

        // "{T}: Add one mana of any color." — modeled as five ManaAbility
        // instances (one per WUBRG), the Birds of Paradise / Paradise Druid
        // pattern. The mana picker satisfies any single colour pip via these.
        var manaAbilities = loamspeaker.Abilities.OfType<ManaAbility>().ToList();
        manaAbilities.Should().HaveCount(5, "one ManaAbility per WUBRG colour");

        // Each colour is produced exactly once across the five abilities.
        manaAbilities.Count(a => a.ManaGenerated.White == 1).Should().Be(1);
        manaAbilities.Count(a => a.ManaGenerated.Blue == 1).Should().Be(1);
        manaAbilities.Count(a => a.ManaGenerated.Black == 1).Should().Be(1);
        manaAbilities.Count(a => a.ManaGenerated.Red == 1).Should().Be(1);
        manaAbilities.Count(a => a.ManaGenerated.Green == 1).Should().Be(1);
    }

    [Fact]
    public void HasActivatedAnimateAbility_TapCost_SorcerySpeed()
    {
        var loamspeaker = (Creature)NamedCardFactory.Create("Llanowar Loamspeaker", _alice);

        // The non-mana activated ability is the land-animate ability. (Mana
        // abilities are ManaAbility, not ActivatedAbility, so this Single()
        // isolates the animate ability.)
        var ability = loamspeaker.Abilities.OfType<ActivatedAbility>().Single();
        ability.Costs.Should().ContainSingle("the animate ability's only cost is {T}");
        ability.TargetRequests.Should().ContainSingle("the animation targets exactly one land");
        ability.IsSorcerySpeed.Should().BeTrue(
            "the oracle text says \"Activate only as a sorcery\" (CR 605 / CR 307.1)");
    }
}
