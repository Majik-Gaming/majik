using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardData.Factories;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Costs;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.Spells;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Xunit;
using Majik.TestSupport;

namespace Majik.Core.Tests.CardData.Factories;

/// <summary>
/// Unit tests for Arena of Glory (Modern Horizons 3, Land).
///
/// Oracle text:
///   "This land enters tapped unless you control a Mountain."
///   "{T}: Add {R}."
///   "{R}, {T}, Exert this land: Add {R}{R}. If that mana is spent on a
///    creature spell, it gains haste until end of turn. (An exerted
///    permanent won't untap during your next untap step.)"
///
/// Covers:
/// - Card identity (Land, non-legendary, owner/controller).
/// - ETB tapped unless you control a Mountain (CR 614.1c) via the
///   <see cref="ConditionalEntersTappedReplacement"/> over a ReplacementBus.
/// - {T}: Add {R} — vanilla red mana ability.
/// - Exert ability: pays {R} from the pool + taps the land, adds {R}{R},
///   and marks the land "doesn't untap during your next untap step" (CR
///   502.1 — the exert clause).
/// - Mana provenance: the {R}{R} produced by the exert ability grants the
///   creature spell it pays for haste until end of turn (CR 702.10); a
///   noncreature spell paid with that mana gets nothing, and a creature
///   spell paid with non-exert mana gets nothing.
/// - NamedCardFactory dispatcher resolves "Arena of Glory".
/// </summary>
[Trait("Color", "C")]
public class ArenaOfGloryFactoryTests : IDisposable
{
    private readonly TestGame _game = new();
    private Player _alice => _game.Alice;

    public void Dispose() => UntapStepRestrictions.Clear();

    private static ManaAbility SimpleRedTap(Land land) =>
        land.Abilities.OfType<ManaAbility>()
            .Single(m => m.ManaGenerated.Red == 1 && m.ManaGenerated.TotalValue == 1);

    private static ManaAbility ExertDoubleRed(Land land) =>
        land.Abilities.OfType<ManaAbility>()
            .Single(m => m.ManaGenerated.Red == 2);

    // -----------------------------------------------------------------------
    // Identity
    // -----------------------------------------------------------------------

    [Fact]
    public void ArenaOfGlory_IsLand()
    {
        var land = (Land)_game.Game.CreateCard(_alice, "Arena of Glory");
        land.HasType(CardType.Land).Should().BeTrue();
    }

    [Fact]
    public void ArenaOfGlory_NameIsCorrect()
    {
        var land = (Land)_game.Game.CreateCard(_alice, "Arena of Glory");
        land.Name.Should().Be("Arena of Glory");
    }

    [Fact]
    public void ArenaOfGlory_OwnerAndControllerAreSet()
    {
        var land = (Land)_game.Game.CreateCard(_alice, "Arena of Glory");
        land.Owner.Should().BeSameAs(_alice);
        land.Controller.Should().BeSameAs(_alice);
    }

    [Fact]
    public void ArenaOfGlory_IsNotLegendary()
    {
        var land = (Land)_game.Game.CreateCard(_alice, "Arena of Glory");
        land.HasSupertype(CardSupertype.Legendary).Should().BeFalse();
    }

    [Fact]
    public void ArenaOfGlory_NamedCardFactory_ResolvesShape()
    {
        var card = NamedCardFactory.Create("Arena of Glory", _alice);

        card.Should().NotBeNull();
        card!.Name.Should().Be("Arena of Glory");
        card.HasType(CardType.Land).Should().BeTrue();
        // {T}: Add {R} + the {R}{R} exert ability.
        card.Abilities.OfType<ManaAbility>().Should().HaveCount(2);
    }

    // -----------------------------------------------------------------------
    // ETB tapped unless you control a Mountain (CR 614.1c)
    // -----------------------------------------------------------------------

    [Fact]
    public void ArenaOfGlory_EntersTapped_WhenNoMountainControlled()
    {
        var bus = _game.Services.Replacements;
        var alice = _game.Alice;
        var land = (Land)_game.Game.CreateCard(alice, "Arena of Glory");

        var intent = new ZoneMoveIntent(
            Card: land,
            FromZone: ZoneType.Hand,
            ToZone: ZoneType.Battlefield,
            Controller: alice);

        var after = bus.Apply(intent);
        after.Should().NotBeNull();
        after!.EntersTapped.Should().BeTrue(
            "Arena of Glory enters tapped when its controller has no Mountain");
    }

    [Fact]
    public void ArenaOfGlory_EntersUntapped_WhenControllerHasMountain()
    {
        var bus = _game.Services.Replacements;
        var alice = _game.Alice;
        var mountain = (Land)_game.Game.CreateCard(alice, "Mountain");
        _game.Place(alice, mountain);

        var land = (Land)_game.Game.CreateCard(alice, "Arena of Glory");

        var intent = new ZoneMoveIntent(
            Card: land,
            FromZone: ZoneType.Hand,
            ToZone: ZoneType.Battlefield,
            Controller: alice);

        var after = bus.Apply(intent);
        after.Should().NotBeNull();
        after!.EntersTapped.Should().BeFalse(
            "Arena of Glory enters untapped when its controller has a Mountain");
    }

    [Fact]
    public void ArenaOfGlory_EntersTapped_WhenOnlyOpponentHasMountain()
    {
        var bus = _game.Services.Replacements;
        var alice = _game.Alice;
        var bob = _game.Bob;
        var mountain = (Land)_game.Game.CreateCard(bob, "Mountain");
        _game.Place(bob, mountain);

        var land = (Land)_game.Game.CreateCard(alice, "Arena of Glory");

        var intent = new ZoneMoveIntent(
            Card: land,
            FromZone: ZoneType.Hand,
            ToZone: ZoneType.Battlefield,
            Controller: alice);

        var after = bus.Apply(intent);
        after.Should().NotBeNull();
        after!.EntersTapped.Should().BeTrue(
            "only the controller's own Mountains turn off the tapped clause");
    }
    // -----------------------------------------------------------------------
    // {T}: Add {R}
    // -----------------------------------------------------------------------

    [Fact]
    public void ArenaOfGlory_HasSimpleRedTapAbility()
    {
        var land = (Land)_game.Game.CreateCard(_alice, "Arena of Glory");
        var tap = SimpleRedTap(land);
        tap.ManaGenerated.Red.Should().Be(1);
        tap.ManaGenerated.TotalValue.Should().Be(1);
    }

    [Fact]
    public void ArenaOfGlory_SimpleRedTap_TapsLandAndAddsRed()
    {
        var alice = _game.Alice;
        var land = (Land)_game.Game.CreateCard(alice, "Arena of Glory");
        var produced = SimpleRedTap(land).Activate();

        produced.Red.Should().Be(1);
        land.IsTapped.Should().BeTrue();
    }

    // -----------------------------------------------------------------------
    // Exert ability — {R}, {T}, Exert: Add {R}{R}
    // -----------------------------------------------------------------------

    [Fact]
    public void ArenaOfGlory_ExertAbility_ProducesDoubleRed()
    {
        var land = (Land)_game.Game.CreateCard(_alice, "Arena of Glory");
        ExertDoubleRed(land).ManaGenerated.Red.Should().Be(2);
    }

    [Fact]
    public void ArenaOfGlory_ExertAbility_CannotActivateWithoutRedInPool()
    {
        var alice = _game.Alice;
        var land = (Land)_game.Game.CreateCard(alice, "Arena of Glory");

        ExertDoubleRed(land).CanActivate().Should().BeFalse(
            "the {R} portion of the cost must be in the pool to activate");
    }

    [Fact]
    public void ArenaOfGlory_ExertAbility_CannotActivateWhenTapped()
    {
        var alice = _game.Alice;
        alice.AddManaToPool(ManaCost.Parse("R"));
        var land = (Land)_game.Game.CreateCard(alice, "Arena of Glory");
        land.Tap();

        ExertDoubleRed(land).CanActivate().Should().BeFalse(
            "the {T} portion of the cost requires an untapped land");
    }

    [Fact]
    public void ArenaOfGlory_ExertAbility_PaysRedAndTapsAndAddsDoubleRed()
    {
        var alice = _game.Alice;
        alice.AddManaToPool(ManaCost.Parse("R"));
        var land = (Land)_game.Game.CreateCard(alice, "Arena of Glory");
        _game.Place(land.Owner!, land, Majik.Core.Zones.ZoneType.Battlefield);
        var activator = new ManaAbilityActivator();

        var produced = activator.ActivateManaAbility(ExertDoubleRed(land), alice);

        produced.Red.Should().Be(2, "exert produces {R}{R}");
        land.IsTapped.Should().BeTrue("{T} cost tapped the land");
        // Started with 1 R, the {R} cost consumed it, then +2 R produced.
        alice.ManaPool.Red.Should().Be(2,
            "the {R} cost was paid and {R}{R} was added to the pool");
    }

    [Fact]
    public void ArenaOfGlory_ExertAbility_MarksLandDoesNotUntapNextUntapStep()
    {
        var alice = _game.Alice;
        alice.AddManaToPool(ManaCost.Parse("R"));
        var land = (Land)_game.Place(alice, "Arena of Glory");

        UntapStepRestrictions.ShouldSkipUntap(land, alice).Should().BeFalse(
            "no exert yet");

        ExertDoubleRed(land).Activate();

        UntapStepRestrictions.ShouldSkipUntap(land, alice).Should().BeTrue(
            "an exerted permanent won't untap during its controller's next untap step (CR 701.43a)");
    }

    // -----------------------------------------------------------------------
    // Mana provenance — "if that mana is spent on a creature spell, it gains
    // haste until end of turn" (CR 702.10)
    // -----------------------------------------------------------------------

    [Fact]
    public void ArenaOfGlory_ExertActivation_TagsManaWithSlotProvenance()
    {
        var alice = _game.Alice;
        alice.AddManaToPool(ManaCost.Parse("R"));
        var land = (Land)_game.Game.CreateCard(alice, "Arena of Glory");
        _game.Place(land.Owner!, land, Majik.Core.Zones.ZoneType.Battlefield);
        var exert = ExertDoubleRed(land);

        RiderUnits(alice).Should().BeEmpty();

        new ManaAbilityActivator().ActivateManaAbility(exert, alice);

        // {R}{R} produced → two red provenance slots tagged with the exert
        // ability (CR 106.4). The paid {R} from the pool was untagged, so it
        // adds no slots.
        RiderUnits(alice).Should().HaveCount(2);
        RiderUnits(alice).Should().OnlyContain(u =>
            u.Color == ManaColor.Red && u.Source == land.Ref && ReferenceEquals(u.Rider, exert.Rider));
    }

    [Fact]
    public async Task ArenaOfGlory_CreatureSpellPaidWithExertMana_GainsHaste()
    {
        var alice = _game.Alice;
        var land = (Land)_game.Place(alice, "Arena of Glory");
        _game.AddMana(alice, "R");
        new ManaAbilityActivator().ActivateManaAbility(ExertDoubleRed(land), alice);

        var creature = (Creature)_game.Place(alice, "Grim Lavamancer", ZoneType.Hand);
        (await _game.CastAsync(alice, creature)).Should().BeTrue();
        await _game.ResolveAsync();
        CombatAbilities.HasHaste(creature).Should().BeTrue();
    }

    [Fact]
    public void ArenaOfGlory_NoncreatureSpellPaidWithExertMana_GetsNoHaste()
    {
        var alice = _game.Alice;
        alice.AddManaToPool(ManaCost.Parse("R"));
        var land = (Land)_game.Game.CreateCard(alice, "Arena of Glory");
        _game.Place(land.Owner!, land, Majik.Core.Zones.ZoneType.Battlefield);
        new ManaAbilityActivator().ActivateManaAbility(ExertDoubleRed(land), alice);

        var bolt = new Instant("Bolt", "R") { Owner = alice };
        _game.Place(alice, bolt, ZoneType.Hand);
        var resolver = new ManaPaymentResolver();
        resolver.Pay(alice, ManaCost.Parse("R"), Array.Empty<ICard>(), spentOn: bolt, out _, out _)
            .Should().BeTrue();

        // The provenance slot was consumed (spent on a noncreature) — the
        // reaction fired but granted nothing; one tagged slot remains floating.
        RiderUnits(alice).Should().HaveCount(1,
            "one exert {R} was spent on the noncreature; the other is still floating");
    }

    [Fact]
    public void ArenaOfGlory_CreatureSpellWithoutExertMana_GetsNoHaste()
    {
        var alice = _game.Alice;
        // No exert — just plain (untagged) red mana in the pool.
        alice.AddManaToPool(ManaCost.Parse("RR"));

        var goblin = new Creature("Goblin", "R", 1, 1) { Owner = alice, ActiveEffects = _game.Services.Effects };
        _game.Place(alice, goblin, ZoneType.Hand);
        var resolver = new ManaPaymentResolver();
        resolver.Pay(alice, ManaCost.Parse("R"), Array.Empty<ICard>(), spentOn: goblin, out _, out _)
            .Should().BeTrue();

        Resolve(goblin);
CombatAbilities.HasHaste(goblin).Should().BeFalse(
            "a creature paid with ordinary mana gets no haste — provenance is required");
    }

    [Fact]
    public async Task ArenaOfGlory_UnrelatedLaterSpell_DoesNotGetHaste()
    {
        var alice = _game.Alice;
        var land = (Land)_game.Place(alice, "Arena of Glory");
        _game.AddMana(alice, "R");
        new ManaAbilityActivator().ActivateManaAbility(ExertDoubleRed(land), alice);

        var first = (Creature)_game.Place(alice, "Young Pyromancer", ZoneType.Hand);
        (await _game.CastAsync(alice, first)).Should().BeTrue();
        await _game.ResolveAsync();
        CombatAbilities.HasHaste(first).Should().BeTrue();
        RiderUnits(alice).Should().BeEmpty();

        var second = (Creature)_game.Place(alice, "Grim Lavamancer", ZoneType.Hand);
        _game.AddMana(alice, "R");
        (await _game.CastAsync(alice, second)).Should().BeTrue();
        await _game.ResolveAsync();
        CombatAbilities.HasHaste(second).Should().BeFalse();
    }

    [Fact]
    public async Task ArenaOfGlory_ManaFromTaggedSource_TriggersReaction_UntaggedSourceDoesNot()
    {
        var alice = _game.Alice;
        var land = (Land)_game.Place(alice, "Arena of Glory");
        _game.AddMana(alice, "R");
        new ManaAbilityActivator().ActivateManaAbility(ExertDoubleRed(land), alice);
        _game.AddMana(alice, "R");
        RiderUnits(alice).Should().HaveCount(2, "only Arena's exert mana is tagged");

        var creature = (Creature)_game.Place(alice, "Grim Lavamancer", ZoneType.Hand);
        (await _game.CastAsync(alice, creature)).Should().BeTrue();
        await _game.ResolveAsync();
        CombatAbilities.HasHaste(creature).Should().BeTrue();
        RiderUnits(alice).Should().HaveCount(1);
        alice.ManaPool.Total.Should().Be(2);
    }

    [Fact]
    public void Player_EmptyManaPool_ClearsSlotProvenance()
    {
        var alice = _game.Alice;
        alice.AddManaToPool(ManaCost.Parse("R"));
        var land = (Land)_game.Game.CreateCard(alice, "Arena of Glory");
        _game.Place(land.Owner!, land, Majik.Core.Zones.ZoneType.Battlefield);
        new ManaAbilityActivator().ActivateManaAbility(ExertDoubleRed(land), alice);
        RiderUnits(alice).Should().HaveCount(2);

        alice.EmptyManaPool();

        RiderUnits(alice).Should().BeEmpty(
            "slot provenance dies with the floating mana at end of step/phase (CR 500.4)");
    }

    /// <summary>The units in the pool that carry a rider (CR 106.6).</summary>
    private static IReadOnlyList<Majik.Core.Mana.ManaUnit> RiderUnits(Majik.Core.Players.Player player) =>
        player.ManaPool.Units.Where(u => u.Rider is not null).ToList();

    /// <summary>The spell resolves: the haste applies to the permanent the
    /// creature spell becomes (CR 611.2, 400.7), via the stack.</summary>
    private void Resolve(Creature spell)
    {
        _game.Services.Zones.MoveCard(spell, ZoneType.Hand, ZoneType.Stack, spell.Owner!);
        _game.Services.Zones.MoveCard(spell, ZoneType.Stack, ZoneType.Battlefield, spell.Owner!);
    }
}
