using Majik.Core.CardData;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Xunit;

namespace Majik.Core.Tests.CardData.Factories;

/// <summary>Werefox Bodyguard's build contracts.</summary>
[Trait("Color", "W")]
public class WerefoxBodyguardFactoryTests
{
    private readonly Player _alice = new("Alice", 20);

    [Fact]
    public void WerefoxBodyguard_Identity()
    {
        var c = (Creature)NamedCardFactory.Create("Werefox Bodyguard", _alice);

        c.Name.Should().Be("Werefox Bodyguard");
        c.ManaCost.Should().Be("{1}{W}{W}");
        c.HasType(CardType.Creature).Should().BeTrue();
        c.HasSubtype(CardSubtype.Elf).Should().BeTrue();
        c.HasSubtype(CardSubtype.Fox).Should().BeTrue();
        c.HasSubtype(CardSubtype.Knight).Should().BeTrue();
        c.Power.Should().Be(2);
        c.Toughness.Should().Be(2);
        c.Owner.Should().BeSameAs(_alice);
        c.Controller.Should().BeSameAs(_alice);

        // CR 702.8 — Flash, materialised from the JSON keywords array.
        c.Abilities.OfType<KeywordAbility>()
            .Should().Contain(k => k.Keyword == "Flash", "printed Flash keyword");

        c.Abilities.OfType<TriggeredAbility>().Should().ContainSingle()
            .Which.TargetRequests.Should().ContainSingle("the enters ability targets a permanent");
        c.Abilities.OfType<ActivatedAbility>().Should().ContainSingle(
            "the {1}{W}, Sacrifice: gain 2 life ability");
    }

    [Fact]
    public void WerefoxBodyguard_Etb_IsOptional()
    {
        var werefox = (Creature)NamedCardFactory.Create("Werefox Bodyguard", _alice);

        var etb = EtbTrigger(werefox);
        etb.TargetRequests.Should().ContainSingle();
        etb.TargetRequests[0].MinTargets.Should().Be(0,
            "'up to one … target' is an optional 0..1 target (CR 115.1b)");
        etb.TargetRequests[0].MaxTargets.Should().Be(1);
    }

    private static TriggeredAbility EtbTrigger(Creature card) =>
        card.Abilities.OfType<TriggeredAbility>()
            .Single(t => t.TargetRequests.Count == 1);
}
