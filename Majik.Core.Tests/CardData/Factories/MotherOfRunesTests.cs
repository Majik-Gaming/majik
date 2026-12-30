using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Rules;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Xunit;
using Majik.TestSupport;
using Majik.Core.Tests.Helpers;
using Creature = Majik.Core.Cards.Creature;

namespace Majik.Core.Tests.CardData.Factories;

/// <summary>
/// Unit tests for Mother of Runes, as built by <see cref="NamedCardFactory"/>.
///
/// Creature — Human Cleric 1/1. Oracle text (verified against Scryfall
/// 2026-06-01):
///   "{T}: Target creature you control gains protection from the color of
///    your choice until end of turn."
///
/// Covers:
/// - Identity (name, type, Human + Cleric subtypes, {W} mana cost, 1/1,
///   owner/controller) materialised from the embedded JSON definition.
/// - NamedCardFactory dispatch.
/// - Activated-ability shape: {T} (tap) cost; 1..1 "target creature you
///   control" target request.
/// The colour chosen as the ability resolves is covered in real games (ChosenColorProtectionInAGameTests).
/// </summary>
[Trait("Color", "W")]
public class MotherOfRunesTests
{
    private readonly Player _alice = new("Alice", 20);

    // -----------------------------------------------------------------------
    // Identity + dispatch
    // -----------------------------------------------------------------------

    [Fact]
    public void MotherOfRunes_Identity()
    {
        var c = (Creature)NamedCardFactory.Create("Mother of Runes", _alice);

        c.Name.Should().Be("Mother of Runes");
        c.ManaCost.Should().Be("{W}");
        c.HasType(CardType.Creature).Should().BeTrue();
        c.HasSubtype(CardSubtype.Human).Should().BeTrue("Mother of Runes is a Human");
        c.HasSubtype(CardSubtype.Cleric).Should().BeTrue("Mother of Runes is a Cleric");
        c.GetPower().Should().Be(1);
        c.GetToughness().Should().Be(1);
        c.Owner.Should().BeSameAs(_alice);
        c.Controller.Should().BeSameAs(_alice);
    }
    // -----------------------------------------------------------------------
    // Activated-ability shape
    // -----------------------------------------------------------------------

    [Fact]
    public void MotherOfRunes_Ability_HasTapCost_AndCreatureTargetRequest()
    {
        var c = (Creature)NamedCardFactory.Create("Mother of Runes", _alice);

        var ability = c.Abilities.OfType<ActivatedAbility>().Single();

        ability.Costs.OfType<AdditionalCost>().Should().ContainSingle()
            .Which.CostType.Should().Be(AdditionalCostType.Tap,
                "the printed activation cost is {T}");

        ability.TargetRequests.Should().ContainSingle();
        var request = ability.TargetRequests.Single();
        request.MinTargets.Should().Be(1);
        request.MaxTargets.Should().Be(1);
        request.Description.Should().Contain("creature you control",
            "the ability targets a creature you control (CR 602.1)");
    }

    // -----------------------------------------------------------------------
    // Resolution — protection grant
    // -----------------------------------------------------------------------

    // -----------------------------------------------------------------------
    // Can target itself — no "another" gate (CR 602.1)
    // -----------------------------------------------------------------------

    // -----------------------------------------------------------------------
    // Candidate gatherer includes the source itself
    // -----------------------------------------------------------------------

    [Fact]
    public void MotherOfRunes_CandidateGatherer_IncludesItself()
    {
        var mother = (Creature)NamedCardFactory.Create("Mother of Runes", _alice);
        _alice.Zones.Battlefield.AddCard(mother);
        mother.SetZone(ZoneType.Battlefield);

        var ability = mother.Abilities.OfType<ActivatedAbility>().Single();
        var candidates = ability.TargetRequests.Single()
            .CandidatesIn(ContextResolve.Game(_alice, _alice), mother);

        candidates.Should().Contain(mother,
            "'target creature you control' includes Mother of Runes itself");
    }

    // -----------------------------------------------------------------------
    // agatha-mother-of-runes-style-candidate-gatherer-controller-rebind —
    // when Mother of Runes' "target creature YOU control" ability is re-homed
    // onto a new bearer controlled by a DIFFERENT player (Agatha's Soul
    // Cauldron grant, CR 707.2 / 613.1f), the candidate gatherer must read the
    // NEW controller's battlefield, not the exiled card's owner's: "you" is
    // whoever is choosing (CR 109.5).
    // -----------------------------------------------------------------------

    [Fact]
    public void MotherOfRunes_RebindTo_GathererReadsNewControllersBoard()
    {
        var alice = new Player("Alice", 20);
        var bob = new Player("Bob", 20);

        // Mother of Runes owned + controlled by Alice (the would-be exiled card).
        var mother = (Creature)NamedCardFactory.Create("Mother of Runes", alice);
        alice.Zones.Battlefield.AddCard(mother);
        mother.SetZone(ZoneType.Battlefield);

        // Bob (the bearer's controller) controls a creature; Alice's board has
        // ONLY Mother of Runes. A sound re-home must gather Bob's creature.
        var bearer = (Creature)NamedCardFactory.Create("Mother of Runes", bob); // stand-in bearer creature
        bob.Zones.Battlefield.AddCard(bearer);
        bearer.SetZone(ZoneType.Battlefield);

        var aliceCreature = new Creature("Alice Bear", "1G", 2, 2);
        aliceCreature.SetOwner(alice);
        aliceCreature.SetController(alice);
        alice.Zones.Battlefield.AddCard(aliceCreature);
        aliceCreature.SetZone(ZoneType.Battlefield);

        var bobCreature = new Creature("Bob Bear", "1G", 2, 2);
        bobCreature.SetOwner(bob);
        bobCreature.SetController(bob);
        bob.Zones.Battlefield.AddCard(bobCreature);
        bobCreature.SetZone(ZoneType.Battlefield);

        var realAbility = mother.Abilities.OfType<ActivatedAbility>().Single();

        // Re-home onto the Bob-controlled bearer (what Agatha's grant does).
        var rebound = realAbility.RebindTo(bearer, bob);

        var candidates = rebound.TargetRequests.Single().CandidatesIn(ContextResolve.Game(bob, bob, alice), bearer);

        candidates.Should().Contain(bobCreature,
            "the re-homed 'target creature you control' gathers the NEW controller's board");
        candidates.Should().Contain(bearer,
            "the bearer itself is a creature the new controller controls");
        candidates.Should().NotContain(aliceCreature,
            "the gatherer must NOT read the exiled card owner's board after re-home");
        candidates.Should().NotContain(mother,
            "the original source's owner board is no longer the scope");
    }
}
