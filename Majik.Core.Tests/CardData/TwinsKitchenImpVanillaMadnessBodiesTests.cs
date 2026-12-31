using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.ValueObjects;
using Xunit;
using Creature = Majik.Core.Cards.Creature;

namespace Majik.Core.Tests.CardData;

/// <summary>
/// Pay-down for the <c>twins-of-maurer-estate-kitchen-imp-vanilla-madness-bodies</c>
/// deferral — the vanilla Madness card BODIES whose madness line already works
/// intrinsically (CR 702.35 via the printed cost reader + the
/// <c>Fx.DiscardCard</c> funnel). Each card is a JSON def / CardDef-DSL shape +
/// thin <c>[CardName]</c> factory mapping onto an already-shipped primitive:
///
///   - Twins of Maurer Estate — 3/5 Vampire with Madness.
///   - Kitchen Imp — 2/2 Imp with Flying + Haste.
///   - Ichor Slick — Sorcery, "target creature gets -3/-3 until end of turn".
///   - Just the Wind — Instant, "return target creature to its owner's hand".
///   - Terminal Agony — Sorcery, "destroy target creature".
///   - Nagging Thoughts — Sorcery, look at top two, one to hand, the other to GY.
///
/// (Murderous Compulsion — the seventh unblocked card — was already implemented;
/// not re-tested here.) Madness fires the instant the factory ships, so each
/// card is also confirmed present in the printed cost reader.
/// </summary>
public class TwinsKitchenImpVanillaMadnessBodiesTests
{
    private readonly Player _alice = new("Alice", 20);

    // -----------------------------------------------------------------------
    // Madness intrinsic — every card stays catalogued (CR 702.35)
    // -----------------------------------------------------------------------

    [Theory]
    [InlineData("Twins of Maurer Estate", "{2}{B}")]
    [InlineData("Kitchen Imp", "{B}")]
    [InlineData("Ichor Slick", "{3}{B}")]
    [InlineData("Just the Wind", "{U}")]
    [InlineData("Terminal Agony", "{B}{R}")]
    [InlineData("Nagging Thoughts", "{1}{U}")]
    public void ThePhysicalPrintHasTheMadnessCost(string name, string madnessCost)
    {
        var print = EmbeddedCardRepository.Shared.GetByName(name)!.Print;
        Majik.Core.CardText.DiscardCastFamily.ReadLegacyMadness(print.Faces[0].Printed.OracleText).Should().Be(ManaCost.Parse(madnessCost),
            $"{name}'s catalogued madness cost is {madnessCost}");
    }

    // -----------------------------------------------------------------------
    // Twins of Maurer Estate — vanilla 3/5 Vampire
    // -----------------------------------------------------------------------

    [Fact]
    public void TwinsOfMaurerEstate_Identity_Madness()
    {
        var c = (Creature)NamedCardFactory.Create("Twins of Maurer Estate", _alice);

        c.Name.Should().Be("Twins of Maurer Estate");
        c.ManaCost.Should().Be("{4}{B}");
        c.HasType(CardType.Creature).Should().BeTrue();
        c.HasSubtype(CardSubtype.Vampire).Should().BeTrue();
        c.BasePower.Should().Be(3);
        c.BaseToughness.Should().Be(5);
        c.Owner.Should().BeSameAs(_alice);
        c.Controller.Should().BeSameAs(_alice);

        var keyword = c.Abilities.OfType<KeywordAbility>().Should().ContainSingle().Which;
        keyword.Keyword.Should().Be("Madness");
        keyword.Parameter.Should().Be("{2}{B}");
        c.PrintedMadnessCost.Should().Be(ManaCost.Parse("{2}{B}"));
        c.Abilities.OfType<TriggeredAbility>().Should().BeEmpty();
        c.Abilities.OfType<ActivatedAbility>().Should().BeEmpty();
    }

    // -----------------------------------------------------------------------
    // Kitchen Imp — 2/2 Imp, Flying + Haste
    // -----------------------------------------------------------------------

    [Fact]
    public void KitchenImp_Identity_FlyingHaste()
    {
        var c = (Creature)NamedCardFactory.Create("Kitchen Imp", _alice);

        c.Name.Should().Be("Kitchen Imp");
        c.ManaCost.Should().Be("{3}{B}");
        c.HasType(CardType.Creature).Should().BeTrue();
        c.HasSubtype(CardSubtype.Imp).Should().BeTrue();
        c.BasePower.Should().Be(2);
        c.BaseToughness.Should().Be(2);

        var keywords = c.Abilities.OfType<KeywordAbility>().Select(k => k.Keyword).ToList();
        keywords.Should().Contain("Flying", "CR 702.9");
        keywords.Should().Contain("Haste", "CR 702.10");

        c.Abilities.OfType<TriggeredAbility>().Should().BeEmpty();
        c.Abilities.OfType<ActivatedAbility>().Should().BeEmpty();
    }

    // -----------------------------------------------------------------------
    // Ichor Slick — Sorcery, target creature gets -3/-3 until end of turn
    // -----------------------------------------------------------------------

    [Fact]
    public void IchorSlick_Identity()
    {
        var c = NamedCardFactory.Create("Ichor Slick", _alice);

        c.Should().BeOfType<Sorcery>();
        c.Name.Should().Be("Ichor Slick");
        c.ManaCost.Should().Be("{2}{B}");
        c.HasType(CardType.Sorcery).Should().BeTrue();
    }

    // -----------------------------------------------------------------------
    // Just the Wind — Instant, return target creature to its owner's hand
    // -----------------------------------------------------------------------

    [Fact]
    public void JustTheWind_Identity()
    {
        var c = NamedCardFactory.Create("Just the Wind", _alice);

        c.Should().BeOfType<Instant>();
        c.Name.Should().Be("Just the Wind");
        c.ManaCost.Should().Be("{1}{U}");
        c.HasType(CardType.Instant).Should().BeTrue();
    }

    // -----------------------------------------------------------------------
    // Terminal Agony — Sorcery, destroy target creature
    // -----------------------------------------------------------------------

    [Fact]
    public void TerminalAgony_Identity()
    {
        var c = NamedCardFactory.Create("Terminal Agony", _alice);

        c.Should().BeOfType<Sorcery>();
        c.Name.Should().Be("Terminal Agony");
        c.ManaCost.Should().Be("{2}{B}{R}");
        c.HasType(CardType.Sorcery).Should().BeTrue();
    }

    // -----------------------------------------------------------------------
    // Nagging Thoughts — look at top two, one to hand, the other to graveyard
    // -----------------------------------------------------------------------

    [Fact]
    public void NaggingThoughts_Identity()
    {
        var c = NamedCardFactory.Create("Nagging Thoughts", _alice);

        c.Should().BeOfType<Sorcery>();
        c.Name.Should().Be("Nagging Thoughts");
        c.ManaCost.Should().Be("{1}{U}");
        c.HasType(CardType.Sorcery).Should().BeTrue();
    }
}
