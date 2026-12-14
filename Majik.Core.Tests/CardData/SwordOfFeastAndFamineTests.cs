using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardData.Factories;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Rules;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Xunit;
using Creature = Majik.Core.Cards.Creature;

namespace Majik.Core.Tests.CardData;

/// <summary>
/// Unit tests for <see cref="SwordOfFeastAndFamineFactory"/> (Mirrodin
/// Besieged, {3}).
///
/// Covers:
/// - Identity (name, type, mana cost, Equipment subtype, owner/controller).
/// - NamedCardFactory dispatch.
/// - Equip {2} activated ability cost.
/// - +2/+2 boost to equipped creature via AttachedBoostEffect (Layer 7c).
/// - Protection from black + green granted to equipped creature
///   (CR 702.16) — surfaced via Rules.Protection.HasProtectionFromColor.
/// - Combat-damage trigger does NOT fire on damage to a creature. What it does when
///   it resolves is a real game: ForcedDiscardsInAGameTests (#5866).
/// </summary>
public class SwordOfFeastAndFamineTests
{
    private readonly Player _alice = new("Alice", 20);
    private readonly Player _bob = new("Bob", 20);

    // -----------------------------------------------------------------------
    // Identity + dispatch
    // -----------------------------------------------------------------------

    [Fact]
    public void SwordOfFeastAndFamine_Identity()
    {
        var c = SwordOfFeastAndFamineFactory.Create(_alice);

        c.Name.Should().Be("Sword of Feast and Famine");
        c.ManaCost.Should().Be("{3}");
        c.HasType(CardType.Artifact).Should().BeTrue();
        c.HasSubtype(CardSubtype.Equipment).Should().BeTrue();
        c.Owner.Should().BeSameAs(_alice);
        c.Controller.Should().BeSameAs(_alice);
    }

    [Fact]
    public void SwordOfFeastAndFamine_DispatchesViaNamedCardFactory()
    {
        var c = NamedCardFactory.Create("Sword of Feast and Famine", _alice);

        c.Should().BeOfType<Artifact>();
        c.Name.Should().Be("Sword of Feast and Famine");
        c.HasSubtype(CardSubtype.Equipment).Should().BeTrue();
        c.Abilities.OfType<TriggeredAbility>().Should().HaveCount(1,
            "combat-damage trigger is attached");
        c.Abilities.OfType<ActivatedAbility>().Should().HaveCount(1,
            "Equip {2} is the only activated ability");
    }

    // -----------------------------------------------------------------------
    // Equip cost
    // -----------------------------------------------------------------------

    [Fact]
    public void SwordOfFeastAndFamine_EquipAbility_HasGenericTwoCost()
    {
        var c = SwordOfFeastAndFamineFactory.Create(_alice);

        var equip = c.Abilities.OfType<ActivatedAbility>().Single();
        var mana = equip.Costs.OfType<ManaCostCost>().Single();

        mana.Cost.Generic.Should().Be(2,
            "Equip {2} is the printed activation cost");
    }

    // -----------------------------------------------------------------------
    // +2/+2 boost
    // -----------------------------------------------------------------------

    [Fact]
    public void SwordOfFeastAndFamine_Equipped_Bear_Becomes_4_4()
    {
        var svc = new ContinuousEffectsService();
        var bear = new Creature("Bear", "1G", 2, 2)
        {
            Owner = _alice,
            Controller = _alice,
            Zone = ZoneType.Battlefield,
            ActiveEffects = svc,
        };
        var sword = SwordOfFeastAndFamineFactory.Create(
            _alice, svc, triggers: null);
        sword.Zone = ZoneType.Battlefield;

        sword.AttachTo(bear);

        bear.GetPower().Should().Be(4, "+2/+2 boost from Sword of Feast and Famine");
        bear.GetToughness().Should().Be(4);
    }

    [Fact]
    public void SwordOfFeastAndFamine_Detach_RestoresPT()
    {
        var svc = new ContinuousEffectsService();
        var bear = new Creature("Bear", "1G", 2, 2)
        {
            Owner = _alice,
            Controller = _alice,
            Zone = ZoneType.Battlefield,
            ActiveEffects = svc,
        };
        var sword = SwordOfFeastAndFamineFactory.Create(
            _alice, svc, triggers: null);
        sword.Zone = ZoneType.Battlefield;
        sword.AttachTo(bear);

        bear.GetPower().Should().Be(4);

        sword.Unattach();

        bear.GetPower().Should().Be(2, "boost lapses on detach (Layer 7c, AttachedBoostEffect.IsActive)");
        bear.GetToughness().Should().Be(2);
    }

    // -----------------------------------------------------------------------
    // Protection from black + green
    // -----------------------------------------------------------------------

    [Fact]
    public void SwordOfFeastAndFamine_Equipped_GainsProtectionFromBlackAndGreen()
    {
        var svc = new ContinuousEffectsService();
        var bear = new Creature("Bear", "1U", 2, 2)
        {
            Owner = _alice,
            Controller = _alice,
            Zone = ZoneType.Battlefield,
            ActiveEffects = svc,
        };
        var sword = SwordOfFeastAndFamineFactory.Create(
            _alice, svc, triggers: null);
        sword.Zone = ZoneType.Battlefield;
        sword.AttachTo(bear);

        // AttachTo() above is a direct call: no layer pass has run since.
        svc.SyncAbilityGrants();

        // CR 702.16 surfaces via Rules.Protection.HasProtectionFromColor
        // by scanning the bearer's Abilities for ProtectionAbility(quality).
        Protection.HasProtectionFromColor(bear, ManaColor.Black).Should().BeTrue(
            "Sword grants protection from black to the equipped creature");
        Protection.HasProtectionFromColor(bear, ManaColor.Green).Should().BeTrue(
            "Sword grants protection from green to the equipped creature");

        // Negative controls — protection only applies to black and green.
        Protection.HasProtectionFromColor(bear, ManaColor.Red).Should().BeFalse(
            "no protection from red is granted");
        Protection.HasProtectionFromColor(bear, ManaColor.Blue).Should().BeFalse(
            "no protection from blue is granted");
        Protection.HasProtectionFromColor(bear, ManaColor.White).Should().BeFalse(
            "no protection from white is granted");
    }

    [Fact]
    public void SwordOfFeastAndFamine_Detach_RevokesProtectionGrants()
    {
        var svc = new ContinuousEffectsService();
        var bear = new Creature("Bear", "1U", 2, 2)
        {
            Owner = _alice,
            Controller = _alice,
            Zone = ZoneType.Battlefield,
            ActiveEffects = svc,
        };
        var sword = SwordOfFeastAndFamineFactory.Create(
            _alice, svc, triggers: null);
        sword.Zone = ZoneType.Battlefield;
        sword.AttachTo(bear);
        svc.SyncAbilityGrants();

        Protection.HasProtectionFromColor(bear, ManaColor.Black).Should().BeTrue();

        sword.Unattach();
        svc.SyncAbilityGrants();

        Protection.HasProtectionFromColor(bear, ManaColor.Black).Should().BeFalse(
            "protection grant is revoked on detach (CR 702.16 — ability granted by the equipment lapses)");
        Protection.HasProtectionFromColor(bear, ManaColor.Green).Should().BeFalse();
    }

    // -----------------------------------------------------------------------
    // Combat-damage-to-a-player trigger
    // -----------------------------------------------------------------------

    [Fact]
    public void SwordOfFeastAndFamine_CombatDamage_ToCreature_DoesNotFire()
    {
        // Oracle text says "combat damage to a player" — damage to a
        // creature target must NOT fire (distinguishes Sword from
        // Umezawa's Jitte, which fires on any combat damage).
        var bear = new Creature("Bear", "1G", 2, 2)
        {
            Owner = _alice,
            Controller = _alice,
            Zone = ZoneType.Battlefield,
        };
        var blocker = new Creature("Blocker", "1G", 2, 2)
        {
            Owner = _bob,
            Controller = _bob,
            Zone = ZoneType.Battlefield,
        };
        var sword = SwordOfFeastAndFamineFactory.Create(_alice);
        _alice.Zones.Battlefield.AddCard(sword);
        sword.SetZone(ZoneType.Battlefield);
        sword.AttachTo(bear);

        var trigger = sword.Abilities.OfType<TriggeredAbility>().Single();
        var dmgEvent = new CombatDamageDealtEvent(bear, blocker, 2);

        trigger.IsTriggered(dmgEvent).Should().BeFalse(
            "the trigger gates on TargetPlayer != null — creature target does not fire");
    }

    [Fact]
    public void SwordOfFeastAndFamine_CombatDamage_FromUnequippedCreature_DoesNotFire()
    {
        var bear = new Creature("Bear", "1G", 2, 2)
        {
            Owner = _alice,
            Controller = _alice,
            Zone = ZoneType.Battlefield,
        };
        var other = new Creature("Other", "1G", 2, 2)
        {
            Owner = _alice,
            Controller = _alice,
            Zone = ZoneType.Battlefield,
        };
        var sword = SwordOfFeastAndFamineFactory.Create(_alice);
        _alice.Zones.Battlefield.AddCard(sword);
        sword.SetZone(ZoneType.Battlefield);
        sword.AttachTo(bear);

        var trigger = sword.Abilities.OfType<TriggeredAbility>().Single();
        // A different creature dealing combat damage to a player → no fire.
        var dmgEvent = new CombatDamageDealtEvent(other, _bob, 2);

        trigger.IsTriggered(dmgEvent).Should().BeFalse(
            "only the equipped creature's combat damage feeds the trigger");
    }
}
