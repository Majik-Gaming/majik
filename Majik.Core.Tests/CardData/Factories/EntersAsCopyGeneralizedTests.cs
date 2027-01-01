using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardData.Factories;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Services;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Xunit;
using Majik.Core.Tests.Helpers;

namespace Majik.Core.Tests.CardData.Factories;

/// <summary>
/// Tests for the generalized enters-as-a-copy mechanism (CR 706.2 / 707.9 /
/// 707.2) closing Spark Double.
///
/// The shared <see cref="EntersAsCopyReplacement"/> generalized path registers
/// a copy effect (so the copy source may be a
/// non-creature artifact, a land, or a planeswalker) plus optional riders:
/// "is an Artifact in addition" (Layer 4), "not legendary" (CR 706.2 strip),
/// and a conditional entry counter (CR 707.9b).
/// </summary>
public class EntersAsCopyGeneralizedTests
{
    private readonly Player _alice = new("Alice", 20);
    private readonly Player _bob = new("Bob", 20);

    // -----------------------------------------------------------------------
    // Spark Double — copy a creature/planeswalker you control; +1/+1 if
    // creature; not legendary.
    // -----------------------------------------------------------------------

    [Fact]
    public void SparkDouble_Identity_Illusion_0_0_Blue3U()
    {
        var sd = NamedCardFactory.BuildRequired<Creature>("Spark Double", _alice);
        sd.Name.Should().Be("Spark Double");
        sd.HasType(CardType.Creature).Should().BeTrue();
        sd.HasSubtype(CardSubtype.Illusion).Should().BeTrue();
        sd.ManaCost.Should().Be("{3}{U}");
        sd.BasePower.Should().Be(0);
        sd.BaseToughness.Should().Be(0);
    }

    [Fact]
    public void SparkDouble_NamedCardFactory_Dispatch_ProducesCreature()
    {
        var card = NamedCardFactory.Create("Spark Double", _alice);
        card.Should().BeOfType<Creature>();
        card.Name.Should().Be("Spark Double");
    }

    [Fact]
    public void SparkDouble_CopiesYourCreature_EntersWithExtraPlusOneCounter()
    {
        var bus = new ReplacementBus();
        var effects = new ContinuousEffectsService();

        var bear = new Creature("Grizzly Bears", "{1}{G}", 2, 2);
        bear.SetOwner(_alice);
        bear.SetController(_alice);
        _alice.Zones.Battlefield.AddCard(bear);
        bear.SetZone(ZoneType.Battlefield);

        var sd = NamedCardFactory.BuildRequired<Creature>("Spark Double", _alice).Bound(bus, effects);
        sd.SetZone(ZoneType.Hand);
        _alice.Zones.Hand.AddCard(sd);

        var zones = new ZoneService(eventBus: null, replacements: bus);
        zones.MoveCard(sd, ZoneType.Hand, ZoneType.Battlefield, _alice);

        // CR 707.9b — copied a creature → enters with an extra +1/+1 counter.
        sd.Counters.Count(Majik.Core.Counters.CounterType.PlusOnePlusOne)
            .Should().Be(1, "CR 707.9b — extra +1/+1 counter when copying a creature");
        // Base 2/2 from the copy + 1/1 from the counter (Layer 7c).
        sd.Power.Should().Be(3, "2/2 copy + 1/1 counter");
        sd.Toughness.Should().Be(3);
    }

    [Fact]
    public void SparkDouble_CopyOfLegendaryCreature_IsNotLegendary()
    {
        var bus = new ReplacementBus();
        var effects = new ContinuousEffectsService();

        var legend = new Creature("Emrakul", "{15}", 15, 15,
            supertypes: new[] { CardSupertype.Legendary });
        legend.SetOwner(_alice);
        legend.SetController(_alice);
        _alice.Zones.Battlefield.AddCard(legend);
        legend.SetZone(ZoneType.Battlefield);

        var sd = NamedCardFactory.BuildRequired<Creature>("Spark Double", _alice).Bound(bus, effects);
        sd.SetZone(ZoneType.Hand);
        _alice.Zones.Hand.AddCard(sd);

        var zones = new ZoneService(eventBus: null, replacements: bus);
        zones.MoveCard(sd, ZoneType.Hand, ZoneType.Battlefield, _alice);

        // CR 706.2 — "it isn't legendary".
        sd.HasEffectiveSupertype(CardSupertype.Legendary).Should().BeFalse();
    }

    [Fact]
    public void SparkDouble_NoCreatureYouControl_EntersAsPrintedZeroZero()
    {
        var bus = new ReplacementBus();
        var effects = new ContinuousEffectsService();

        // Opponent's creature is NOT "a creature you control".
        var enemyBear = new Creature("Grizzly Bears", "{1}{G}", 2, 2);
        enemyBear.SetOwner(_bob);
        enemyBear.SetController(_bob);
        _bob.Zones.Battlefield.AddCard(enemyBear);
        enemyBear.SetZone(ZoneType.Battlefield);

        var sd = NamedCardFactory.BuildRequired<Creature>("Spark Double", _alice).Bound(bus, effects);
        sd.SetZone(ZoneType.Hand);
        _alice.Zones.Hand.AddCard(sd);

        var zones = new ZoneService(eventBus: null, replacements: bus);
        zones.MoveCard(sd, ZoneType.Hand, ZoneType.Battlefield, _alice);

        sd.Counters.Count(Majik.Core.Counters.CounterType.PlusOnePlusOne)
            .Should().Be(0, "no copy → no extra counter");
        sd.Power.Should().Be(0, "no copy source → printed 0/0");
        sd.Toughness.Should().Be(0);
    }

    // -----------------------------------------------------------------------
    // CR 707.2 — a clone of an ability permanent gets the source's printed
    // non-keyword activated / triggered abilities (re-instantiated bound to the
    // clone), not just its keyword markers (deferral pay-down).
    // -----------------------------------------------------------------------

    [Fact]
    public void SparkDouble_CopyOfAbilityCreature_MirrorsPrintedActivatedAbility_BoundToClone()
    {
        var bus = new ReplacementBus();
        var effects = new ContinuousEffectsService();

        // Source creature with a printed "{T}: do X" activated ability (a
        // Prodigal Sorcerer-style pinger). The clone must get this ability bound
        // to ITSELF, not the source.
        var sorcerer = new Creature("Prodigal Sorcerer", "{2}{U}", 1, 1);
        sorcerer.SetOwner(_alice);
        sorcerer.SetController(_alice);
        var printed = new ActivatedAbility(
            source: sorcerer, controller: _alice,
            effects: System.Array.Empty<IEffect>());
        sorcerer.AddAbility(printed);
        _alice.Zones.Battlefield.AddCard(sorcerer);
        sorcerer.SetZone(ZoneType.Battlefield);

        var sd = NamedCardFactory.BuildRequired<Creature>("Spark Double", _alice).Bound(bus, effects);
        sd.SetZone(ZoneType.Hand);
        _alice.Zones.Hand.AddCard(sd);

        var zones = new ZoneService(eventBus: null, replacements: bus);
        zones.MoveCard(sd, ZoneType.Hand, ZoneType.Battlefield, _alice);

        // Drive the layer pass so the grant syncs the mirrored
        // ability onto the clone.
        effects.Compute(sd);

        var mirrored = sd.Abilities.OfType<ActivatedAbility>().Single();
        mirrored.Source.Should().BeSameAs(sd,
            "CR 707.2 — the clone's copy of the printed activated ability is bound to the clone");
        mirrored.Should().NotBeSameAs(printed,
            "a fresh instance was built; the source keeps its own");
        sorcerer.Abilities.OfType<ActivatedAbility>().Single().Source.Should().BeSameAs(sorcerer,
            "the source's own ability is untouched");
    }

    // -----------------------------------------------------------------------
    // Deferral pay-down: copy-of-effective-planeswalker-reclass.
    // Spark Double copying a creature-front DFC currently FLIPPED to its
    // planeswalker back face (an EFFECTIVE planeswalker — CR 712.6). The clone
    // becomes a copy of the PW back: Planeswalker type + back-face loyalty body
    // + back-face loyalty abilities + the CR 707.9b loyalty-counter rider — all
    // on the Option-B transient surface, no re-instancing.
    // -----------------------------------------------------------------------

    [Fact]
    public void SparkDouble_CopyOfFlippedPlaneswalkerBack_BecomesEffectivePlaneswalker_WithLoyaltyCounter()
    {
        var bus = new ReplacementBus();
        var effects = new ContinuousEffectsService();

        // Ral, Monsoon Mage (creature front) flipped to Ral, Leyline Prodigy
        // (planeswalker back, loyalty 2) — an effective planeswalker on the
        // battlefield.
        var ral = RalMonsoonMageFactory.Create(_alice);
        ral.ActiveEffects = effects;
        _alice.Zones.Battlefield.AddCard(ral);
        ral.SetZone(ZoneType.Battlefield);
        ral.MdfcState!.Transform();
        ral.IsEffectivePlaneswalker().Should().BeTrue("Ral is flipped to its PW back");

        var sd = NamedCardFactory.BuildRequired<Creature>("Spark Double", _alice).Bound(bus, effects);
        sd.SetZone(ZoneType.Hand);
        _alice.Zones.Hand.AddCard(sd);

        var zones = new ZoneService(eventBus: null, replacements: bus);
        zones.MoveCard(sd, ZoneType.Hand, ZoneType.Battlefield, _alice);

        // CR 712.6 / 707.2 — the clone copies the PW back face.
        var chars = effects.Compute(sd);
        chars.Types.Should().Contain(CardType.Planeswalker,
            "the clone of a flipped DFC takes the back face's PW type");
        chars.Subtypes.Should().Contain(CardSubtype.Ral);

        // CR 707.9b — copying a planeswalker → enters with an additional loyalty
        // counter (2 starting + 1 rider = 3), on the transient surface.
        sd.IsEffectivePlaneswalker().Should().BeTrue();
        sd.GetEffectiveLoyalty().Should().Be(3,
            "Ral, Leyline Prodigy's loyalty 2 + CR 707.9b's extra loyalty counter");

        // CR 706.2 — and it isn't legendary.
        sd.HasEffectiveSupertype(CardSupertype.Legendary).Should().BeFalse();
    }
}
