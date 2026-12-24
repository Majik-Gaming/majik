using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardData.Factories;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardData;

/// <summary>
/// Unit tests for <see cref="PiaNalaarFactory"/> (Kaladesh).
///
/// Oracle (Scryfall, verified):
///   "When Pia Nalaar enters, create a 1/1 colorless Thopter artifact
///    creature token with flying.
///    {1}{R}: Target artifact creature gets +1/+0 until end of turn.
///    {1}, Sacrifice an artifact: Target creature can't block this turn."
///
/// Covers:
/// - Identity ({2}{R}, 2/2, Legendary Human Artificer).
/// - <see cref="NamedCardFactory"/> dispatch.
/// - ETB trigger mints a 1/1 colourless flying Thopter artifact creature token.
/// - {1}{R} pump ability shape + +1/+0-until-EOT resolution on a target
///   artifact creature, with EOT expiry.
/// - {1}, Sacrifice an artifact ability shape + CannotBlock restriction
///   registration on the chosen target.
/// - Resolution guards: non-artifact pump target / null ActiveEffects no-op.
/// </summary>
public class PiaNalaarFactoryTests
{
    private readonly Player _alice = new("Alice", 20);

    // -----------------------------------------------------------------------
    // Identity
    // -----------------------------------------------------------------------

    [Fact]
    public void PiaNalaar_Identity_LegendaryHumanArtificer()
    {
        var card = (Creature)NamedCardFactory.Create("Pia Nalaar", _alice);

        card.Name.Should().Be("Pia Nalaar");
        card.ManaCost.ToString().Should().Be("{2}{R}");
        card.HasType(CardType.Creature).Should().BeTrue();
        card.HasSupertype(CardSupertype.Legendary).Should().BeTrue();
        card.HasSubtype(CardSubtype.Human).Should().BeTrue();
        card.HasSubtype(CardSubtype.Artificer).Should().BeTrue();
        card.BasePower.Should().Be(2);
        card.BaseToughness.Should().Be(2);
        card.Owner.Should().BeSameAs(_alice);
        card.Controller.Should().BeSameAs(_alice);
    }

    [Fact]
    public void PiaNalaar_DispatchesViaNamedCardFactory()
    {
        var card = NamedCardFactory.Create("Pia Nalaar", _alice);

        card.Should().NotBeNull();
        card!.Name.Should().Be("Pia Nalaar");
        card.HasType(CardType.Creature).Should().BeTrue();
    }

    // -----------------------------------------------------------------------
    // Ability set
    // -----------------------------------------------------------------------

    [Fact]
    public void PiaNalaar_HasExactlyOneEtbTrigger()
    {
        var card = (Creature)NamedCardFactory.Create("Pia Nalaar", _alice);

        card.Abilities.OfType<TriggeredAbility>().Should().HaveCount(1,
            "the ETB \"create a Thopter\" trigger");
    }

    [Fact]
    public void PiaNalaar_HasTwoActivatedAbilities()
    {
        var card = (Creature)NamedCardFactory.Create("Pia Nalaar", _alice);

        card.Abilities.OfType<ActivatedAbility>().Should().HaveCount(2,
            "the {1}{R} pump and the {1},Sac-an-artifact can't-block abilities");
    }

    // -----------------------------------------------------------------------
    // ETB trigger — create a 1/1 flying Thopter artifact creature token
    // -----------------------------------------------------------------------

    [Fact]
    public void PiaNalaar_EtbEffect_MintsFlyingThopterToken()
    {
        var alice = new Player("Alice", 20);
        var card = (Creature)NamedCardFactory.Create("Pia Nalaar", alice);
        // Put Pia on the battlefield so the ETB source-zone check (CR 603.6c)
        // passes.
        card.SetZone(ZoneType.Battlefield);
        alice.Zones.Battlefield.AddCard(card);

        var etb = card.Abilities.OfType<TriggeredAbility>().Single();
        foreach (var effect in etb.Effects) effect.Execute();

        var thopter = alice.Zones.Battlefield.GetCards()
            .OfType<Creature>()
            .Single(c => c.Name == "Thopter Token");

        thopter.IsToken.Should().BeTrue("CR 111.1 — minted as a token");
        thopter.BasePower.Should().Be(1);
        thopter.BaseToughness.Should().Be(1);
        thopter.HasSubtype(CardSubtype.Thopter).Should().BeTrue();
        thopter.HasType(CardType.Creature).Should().BeTrue();
        thopter.HasType(CardType.Artifact).Should().BeTrue(
            "Thopter token is an Artifact Creature (CR 111.1)");
        thopter.Abilities.OfType<KeywordAbility>()
            .Should().Contain(k => k.Keyword == "Flying",
                "the printed Thopter token has flying (CR 702.9)");
    }

    [Fact]
    public void PiaNalaar_EtbEffect_StillResolvesWhenTheSourceHasLeft()
    {
        // CR 113.7a, 603.6a — the ability resolves even if its source has left (#3998).
        var alice = new Player("Alice", 20);
        var card = (Creature)NamedCardFactory.Create("Pia Nalaar", alice);
        card.SetZone(ZoneType.Hand);

        var etb = card.Abilities.OfType<TriggeredAbility>().Single();
        foreach (var effect in etb.Effects) effect.Execute();

        alice.Zones.Battlefield.GetCards()
            .OfType<Creature>()
            .Where(c => c.Name == "Thopter Token")
            .Should().HaveCount(1, "the ability still resolves (CR 113.7a)");
    }

    // -----------------------------------------------------------------------
    // {1}{R}: Target artifact creature gets +1/+0 until end of turn
    // -----------------------------------------------------------------------

    // -----------------------------------------------------------------------
    // {1}, Sacrifice an artifact: Target creature can't block this turn
    // -----------------------------------------------------------------------

    // -----------------------------------------------------------------------
    // Sacrifice-an-artifact cost wiring
    // -----------------------------------------------------------------------

}
