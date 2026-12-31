using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Majik.Core.Zones;
using Xunit;
using Majik.TestSupport;

namespace Majik.Core.Tests.CardData.Factories;

[Trait("Color", "C")]
public class IchorclawMyrTests
{
    private readonly TestGame _game = new();
    private Player _alice => _game.Alice;
    private Creature Create() => (Creature)_game.Game.CreateCard(_alice, "Ichorclaw Myr");

    // -----------------------------------------------------------------------
    // Identity + dispatch
    // -----------------------------------------------------------------------

    [Fact]
    public void IchorclawMyr_Identity_ArtifactCreaturePhyrexianMyr_1_1_Colorless2()
    {
        var myr = Create();

        myr.Name.Should().Be("Ichorclaw Myr");
        myr.ManaCost.Should().Be("{2}");
        myr.ManaCostValue.TotalValue.Should().Be(2);
        myr.HasType(CardType.Creature).Should().BeTrue();
        myr.HasType(CardType.Artifact).Should().BeTrue("CR 205.2a — Artifact Creature carries both card types");
        myr.HasSubtype(CardSubtype.Phyrexian).Should().BeTrue();
        myr.HasSubtype(CardSubtype.Myr).Should().BeTrue();
        myr.BasePower.Should().Be(1);
        myr.BaseToughness.Should().Be(1);
        myr.Owner.Should().BeSameAs(_alice);
        myr.Controller.Should().BeSameAs(_alice);
    }

    [Fact]
    public void IchorclawMyr_IsColorless()
    {
        var myr = Create();

        // {2} is a generic-only cost — no colored pips (CR 105.2c).
        CardColors.GetColors(myr).Should().BeEmpty(
            "Ichorclaw Myr's {2} cost has no colored mana symbols");
    }

    [Fact]
    public void IchorclawMyr_HasInfectKeyword()
    {
        var myr = Create();

        myr.Abilities.OfType<KeywordAbility>()
            .Should().ContainSingle(k => k.Keyword == "Infect",
                "Infect is wired as a KeywordAbility marker (CR 702.90)");
    }

    // -----------------------------------------------------------------------
    // Triggered ability — shape
    // -----------------------------------------------------------------------

    [Fact]
    public void IchorclawMyr_BecomesBlockedTrigger_IsSelfAffecting_NoTargets()
    {
        var myr = Create();

        var trigger = myr.Abilities.OfType<TriggeredAbility>().Should().ContainSingle().Subject;
        trigger.Source.Should().BeSameAs(myr);
        trigger.Controller.Should().BeSameAs(_alice);
        trigger.ActiveZones.Should().Contain(ZoneType.Battlefield);
        trigger.TargetRequests.Should().BeEmpty(
            "the +2/+2 affects the Myr itself — no target is chosen");
    }

}
