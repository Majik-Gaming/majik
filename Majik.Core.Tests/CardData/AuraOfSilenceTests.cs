using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardData;

/// <summary>
/// Tests for Aura of Silence (Tempest, {1}{W}{W}).
///
/// Oracle text:
///   "Artifact and enchantment spells your opponents cast cost {2} more
///    to cast."
///   "Sacrifice Aura of Silence: Destroy target artifact or enchantment."
///
/// Covers:
///   - Card identity (Enchantment, {1}{W}{W}, owner / controller).
///   - <see cref="NamedCardFactory"/> dispatch.
///   - Cost-increase rider: opponents' artifact/enchantment spells cost
///     {2} more; controller's own spells unaffected; non-artifact /
///     non-enchantment spells unaffected.
///   - Ability shape: single <see cref="ActivatedAbility"/> with a
///     sacrifice additional cost and one 1..1 target request.
///   - Resolution: target artifact → destroyed; Aura sacrificed.
///   - Resolution: target enchantment → destroyed; Aura sacrificed.
///   - Activation: an illegal target refuses the activation before payment (CR 602.2b).
///   - Resolution: target off battlefield at resolution → no destroy,
///     Aura still sacrificed (CR 608.2b).
/// </summary>
public class AuraOfSilenceTests
{
    private readonly Player _alice = new("Alice", 20);
    private readonly Player _bob = new("Bob", 20);

    // -----------------------------------------------------------------------
    // Card identity + dispatch
    // -----------------------------------------------------------------------

    [Fact]
    public void AuraOfSilence_IsEnchantment_AtOneWW()
    {
        var aura = (Enchantment)NamedCardFactory.Create("Aura of Silence", _alice);

        aura.Name.Should().Be("Aura of Silence");
        aura.ManaCost.Should().Be("{1}{W}{W}");
        aura.HasType(CardType.Enchantment).Should().BeTrue();
        aura.Owner.Should().BeSameAs(_alice);
        aura.Controller.Should().BeSameAs(_alice);
    }

    [Fact]
    public void NamedCardFactory_DispatchesAuraOfSilence()
    {
        var card = NamedCardFactory.Create("Aura of Silence", _alice);

        card.Should().BeOfType<Enchantment>();
        card.Name.Should().Be("Aura of Silence");
        card.HasType(CardType.Enchantment).Should().BeTrue();
        card.ManaCost.Should().Be("{1}{W}{W}");
    }

    // -----------------------------------------------------------------------
    // Cost-increase rider — "your opponents' artifact/enchantment spells
    // cost {2} more"
    // -----------------------------------------------------------------------

    [Fact]
    public void CostIncrease_OpponentArtifactSpell_PaysTwoMore()
    {
        // Alice has Aura of Silence on the battlefield. Bob casts an
        // artifact spell — its effective cost should be +{2}.
        var aura = (Enchantment)NamedCardFactory.Create("Aura of Silence", _alice);
        _alice.Zones.Battlefield.AddCard(aura);
        aura.SetZone(ZoneType.Battlefield);

        var trinket = new Artifact("Bob's Trinket", "{2}");
        trinket.SetOwner(_bob);
        trinket.SetController(_bob);

        var effective = CostReduction.GetEffectiveCost(
            trinket, _bob, allPlayers: new[] { _alice, _bob });

        effective.Generic.Should().Be(4,
            "Bob's {2} artifact + {2} surcharge from Alice's Aura of Silence");
    }

    [Fact]
    public void CostIncrease_OpponentEnchantmentSpell_PaysTwoMore()
    {
        var aura = (Enchantment)NamedCardFactory.Create("Aura of Silence", _alice);
        _alice.Zones.Battlefield.AddCard(aura);
        aura.SetZone(ZoneType.Battlefield);

        var ench = new Enchantment("Bob's Enchantment", "{3}");
        ench.SetOwner(_bob);
        ench.SetController(_bob);

        var effective = CostReduction.GetEffectiveCost(
            ench, _bob, allPlayers: new[] { _alice, _bob });

        effective.Generic.Should().Be(5,
            "{3} + {2} surcharge for opponent's enchantment");
    }

    [Fact]
    public void CostIncrease_DoesNotApplyToControllersOwnArtifactSpell()
    {
        // Alice controls Aura of Silence and casts her own artifact —
        // "your opponents cast" means Alice is exempt.
        var aura = (Enchantment)NamedCardFactory.Create("Aura of Silence", _alice);
        _alice.Zones.Battlefield.AddCard(aura);
        aura.SetZone(ZoneType.Battlefield);

        var trinket = new Artifact("Alice's Trinket", "{2}");
        trinket.SetOwner(_alice);
        trinket.SetController(_alice);

        var effective = CostReduction.GetEffectiveCost(
            trinket, _alice, allPlayers: new[] { _alice, _bob });

        effective.Generic.Should().Be(2,
            "controller's own artifact spells are not taxed");
    }

    [Fact]
    public void CostIncrease_DoesNotApplyToOpponentNonArtifactNonEnchantmentSpell()
    {
        // Bob casts a creature spell — not artifact, not enchantment —
        // surcharge does not apply.
        var aura = (Enchantment)NamedCardFactory.Create("Aura of Silence", _alice);
        _alice.Zones.Battlefield.AddCard(aura);
        aura.SetZone(ZoneType.Battlefield);

        var bear = new Creature("Grizzly Bears", "{1}{G}", 2, 2);
        bear.SetOwner(_bob);
        bear.SetController(_bob);

        var effective = CostReduction.GetEffectiveCost(
            bear, _bob, allPlayers: new[] { _alice, _bob });

        effective.Generic.Should().Be(1,
            "creature spells aren't taxed by Aura of Silence");
    }

    [Fact]
    public void CostIncrease_AlsoCoversArtifactCreatureSpells()
    {
        // Artifact creatures (e.g. Walking Ballista) are artifact spells —
        // they ARE taxed. Walking Ballista's printed cost is {X}{X} so the
        // baked-in generic component is 0; the +{2} surcharge is what
        // we're asserting on.
        var aura = (Enchantment)NamedCardFactory.Create("Aura of Silence", _alice);
        _alice.Zones.Battlefield.AddCard(aura);
        aura.SetZone(ZoneType.Battlefield);

        var ballista = NamedCardFactory.Create("Walking Ballista", _bob);
        ballista.SetController(_bob);
        ballista.HasType(CardType.Artifact).Should().BeTrue(
            "precondition — Walking Ballista is an artifact creature");
        ballista.HasType(CardType.Creature).Should().BeTrue();

        var baseline = CostReduction.GetEffectiveCost(
            ballista, _bob, allPlayers: new[] { _bob }).Generic;
        var withAura = CostReduction.GetEffectiveCost(
            ballista, _bob, allPlayers: new[] { _alice, _bob }).Generic;

        (withAura - baseline).Should().Be(2,
            "an artifact creature is an artifact spell and is taxed +{2}");
    }

    [Fact]
    public void CostIncrease_NotRegisteredWhenAuraIsNotOnBattlefield()
    {
        // Aura of Silence is in Alice's hand — it must not tax anything.
        // CostReduction.GetEffectiveCost only scans permanents on the
        // battlefield, so the static is automatically inert off-battlefield.
        var aura = (Enchantment)NamedCardFactory.Create("Aura of Silence", _alice);
        _alice.Zones.Hand.AddCard(aura);
        aura.SetZone(ZoneType.Hand);

        var trinket = new Artifact("Bob's Trinket", "{2}");
        trinket.SetOwner(_bob);
        trinket.SetController(_bob);

        var effective = CostReduction.GetEffectiveCost(
            trinket, _bob, allPlayers: new[] { _alice, _bob });

        effective.Generic.Should().Be(2,
            "off-battlefield Aura of Silence does not tax spells");
    }

    // -----------------------------------------------------------------------
    // Sacrifice activated ability
    // -----------------------------------------------------------------------

    [Fact]
    public void AuraOfSilence_HasSingleSacrificeAbility_WithOneTarget()
    {
        var aura = (Enchantment)NamedCardFactory.Create("Aura of Silence", _alice);

        var abilities = aura.Abilities.OfType<ActivatedAbility>().ToList();
        abilities.Should().HaveCount(1);

        var ab = abilities[0];
        var frame = ab.Definition.Should().BeOfType<ActivatedAbilityDef>().Which;
        frame.Costs.Should().Equal(CostDef.SacrificeSelf.ThisEnchantment);

        ab.TargetRequests.Should().ContainSingle();
        ab.TargetRequests[0].MinTargets.Should().Be(1);
        ab.TargetRequests[0].MaxTargets.Should().Be(1);
        ab.TargetRequests[0].Description.Should()
            .Contain("artifact").And.Contain("enchantment");
    }

    [Theory]
    [InlineData("Sol Ring")]
    [InlineData("Glorious Anthem")]
    public async Task Activate_DestroysTargetPermanent_AndSacrificesSelf(string name)
    {
        using var game = new TestGame();
        var target = game.Place(game.Bob, name);
        var aura = game.Place(game.Alice, "Aura of Silence");
        var ability = Assert.Single(aura.Abilities.OfType<ActivatedAbility>());
        var sacrifices = game.Record<PermanentSacrificedEvent>();

        Assert.True(await game.ActivateAsync(game.Alice, ability, target));
        // CR 602.2b, 701.16a. Payment makes the sacrifice before the ability resolves.
        var sacrifice = Assert.Single(sacrifices);
        Assert.Same(aura, sacrifice.SacrificedCard);
        Assert.Same(game.Alice, sacrifice.SacrificingPlayer);
        Assert.False(sacrifice.WasToken);
        Assert.Equal(ZoneType.Graveyard, aura.Zone);
        Assert.Equal(ZoneType.Battlefield, target.Zone);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, target.Zone);
        Assert.Single(sacrifices);
    }

    [Fact]
    public async Task Activate_IllegalTargetCannotBeChosen()
    {
        using var game = new TestGame();
        var bear = game.Place(game.Bob, "Grizzly Bears");
        game.Place(game.Bob, "Sol Ring");
        var aura = game.Place(game.Alice, "Aura of Silence");
        var ability = Assert.Single(aura.Abilities.OfType<ActivatedAbility>());

        Assert.False(await game.ActivateAsync(game.Alice, ability, bear));
        Assert.Equal(ZoneType.Battlefield, aura.Zone);
        Assert.Equal(ZoneType.Battlefield, bear.Zone);
    }

    [Fact]
    public async Task Activate_TargetLeftBattlefield_AuraWasAlreadySacrificed()
    {
        using var game = new TestGame();
        var target = game.Place(game.Bob, "Sol Ring");
        var aura = game.Place(game.Alice, "Aura of Silence");
        var ability = Assert.Single(aura.Abilities.OfType<ActivatedAbility>());

        Assert.True(await game.ActivateAsync(game.Alice, ability, target));
        game.Leave(target, ZoneType.Hand);
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Hand, target.Zone);
        Assert.Equal(ZoneType.Graveyard, aura.Zone);
    }
}
