using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Costs;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Rules;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Creature = Majik.Core.Cards.Creature;

namespace Majik.Core.Tests.CardData;

/// <summary>
/// Tests for Hope of Ghirapur — Legendary Artifact Creature — Thopter
/// 1/1 {0} (Aether Revolt).
///
/// Covers:
/// - Card identity (Legendary supertype, Artifact+Creature, Thopter subtype,
///   mana cost {0}, P/T 1/1) + dispatcher routing.
/// - Flying keyword marker.
/// - Activated ability shape: sole cost is Sacrifice (no mana pip).
/// - Per-turn damage tracking: only players Hope has dealt combat damage
///   to this turn become legal restriction recipients.
/// - Sacrifice resolution: registers a noncreature-spell restriction on
///   the chosen damaged player (CR 601.3); Hope lands in graveyard.
/// - Illegal target (player NOT dealt damage by Hope) no-ops the
///   restriction half (CR 608.2b).
/// - Per-turn damage set clears at TurnStartedEvent.
/// - Noncreature restriction clears at the start of the controller's next
///   turn (CR 514.2); opponent's intermediate turn does NOT clear.
/// </summary>
public class HopeOfGhirapurFactoryTests : IDisposable
{
    private readonly Player _alice = new("Alice", 20);
    private readonly Player _bob = new("Bob", 20);

    public HopeOfGhirapurFactoryTests()
    {
        CastingRestrictions.Clear();
    }

    public void Dispose()
    {
        CastingRestrictions.Clear();
        _game.Dispose();
    }

    // -----------------------------------------------------------------------
    // Identity + dispatch
    // -----------------------------------------------------------------------

    [Fact]
    public void HopeOfGhirapur_Identity()
    {
        var h = (Creature)NamedCardFactory.Create("Hope of Ghirapur", _alice);

        h.Name.Should().Be("Hope of Ghirapur");
        h.ManaCost.Should().Be("{1}");
        h.Power.Should().Be(1);
        h.Toughness.Should().Be(1);
        h.HasType(CardType.Artifact).Should().BeTrue();
        h.HasType(CardType.Creature).Should().BeTrue();
        h.HasSupertype(CardSupertype.Legendary).Should().BeTrue();
        h.HasSubtype(CardSubtype.Thopter).Should().BeTrue();
        h.Owner.Should().BeSameAs(_alice);
        h.Controller.Should().BeSameAs(_alice);
    }

    [Fact]
    public void HopeOfGhirapur_DispatchesViaNamedCardFactory()
    {
        var c = NamedCardFactory.Create("Hope of Ghirapur", _alice);

        c.Should().BeOfType<Creature>();
        c.Name.Should().Be("Hope of Ghirapur");
        c.HasSupertype(CardSupertype.Legendary).Should().BeTrue();
        c.HasSubtype(CardSubtype.Thopter).Should().BeTrue();
    }

    [Fact]
    public void HopeOfGhirapur_HasFlying()
    {
        var h = (Creature)NamedCardFactory.Create("Hope of Ghirapur", _alice);
        CombatAbilities.HasFlying(h).Should().BeTrue("printed Flying keyword");
    }

    // -----------------------------------------------------------------------
    // Activated ability shape
    // -----------------------------------------------------------------------

    [Fact]
    public void HopeOfGhirapur_SacAbility_HasSacrificeCost_AndNoManaCost()
    {
        var h = (Creature)NamedCardFactory.Create("Hope of Ghirapur", _alice);
        var ability = h.Abilities.OfType<ActivatedAbility>().Single();

        ability.Costs.OfType<AdditionalCost>().Should().ContainSingle(
            ac => ac.CostType == AdditionalCostType.Sacrifice,
            "the sole cost is Sacrifice Hope of Ghirapur");
        ability.Costs.OfType<ManaCostCost>().Should().BeEmpty(
            "the printed activation has no mana pip");
    }

    // -----------------------------------------------------------------------
    // Damage history + sacrifice resolution (#5774)
    // -----------------------------------------------------------------------

    private readonly TestGame _game = new(
        alice: new(Deck: ["Island", "Island"]), bob: new(Deck: ["Island", "Island"]));

    private Creature Hope() => (Creature)_game.Place(_game.Alice, "Hope of Ghirapur");

    private void Hit(Player player, Permanent source)
    {
        using var scope = _game.Game.EnterScope();
        DamageFunnel.Deal(player, 1, source, combat: true);
    }

    private static ActivatedAbility Sacrifice(Creature hope) =>
        hope.Abilities.OfType<ActivatedAbility>().Single();

    // The players the one target question of the test offered Alice.
    private IReadOnlyList<object> Offered() =>
        _game.Script(_game.Alice).TargetRequestsSeen.Single().LegalCandidates;

    private bool Restricted(Player player)
    {
        using var scope = _game.Game.EnterScope();
        return CastingRestrictions.CannotCastNoncreatureSpell(player);
    }

    [Fact]
    public async Task SacAbility_OnResolve_AfterCombatDamageToPlayer_RegistersNoncreatureRestriction()
    {
        var hope = Hope();
        Hit(_game.Bob, hope);

        (await _game.ActivateAsync(_game.Alice, Sacrifice(hope), _game.Bob)).Should().BeTrue();
        await _game.ResolveAsync();

        hope.Zone.Should().Be(ZoneType.Graveyard);
        Restricted(_game.Bob).Should().BeTrue();
        Restricted(_game.Alice).Should().BeFalse();
    }

    [Fact]
    public async Task SacAbility_WithNoPlayerDamagedByHope_HasNoTargetAndIsNotActivated()
    {
        var hope = Hope();

        (await _game.ActivateAsync(_game.Alice, Sacrifice(hope))).Should().BeFalse();

        Offered().Should().BeEmpty("no player was dealt combat damage by it (CR 601.2c)");
        hope.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Fact]
    public async Task DamageDealtBy_AnotherSource_DoesNotCountForHope()
    {
        var hope = Hope();
        var other = (Permanent)_game.Place(_game.Alice, "Memnite");
        Hit(_game.Bob, other);

        (await _game.ActivateAsync(_game.Alice, Sacrifice(hope))).Should().BeFalse();

        Offered().Should().BeEmpty("the printed condition is 'dealt combat damage by Hope of Ghirapur'");
    }

    [Fact]
    public async Task ANewTurn_ForgetsTheDamage()
    {
        var hope = Hope();
        Hit(_game.Bob, hope);

        await _game.RunTurnAsync(_game.Bob, 2);

        (await _game.ActivateAsync(_game.Alice, Sacrifice(hope))).Should().BeFalse();

        Offered().Should().BeEmpty();
    }

    [Fact]
    public async Task ControllersNextTurnStart_ClearsNoncreatureRestriction()
    {
        var hope = Hope();
        Hit(_game.Bob, hope);
        (await _game.ActivateAsync(_game.Alice, Sacrifice(hope), _game.Bob)).Should().BeTrue();
        await _game.ResolveAsync();

        await _game.RunTurnAsync(_game.Bob, 2);
        Restricted(_game.Bob).Should().BeTrue("the opponent's turn must not clear the restriction (CR 611.2b)");

        await _game.RunTurnAsync(_game.Alice, 3);
        Restricted(_game.Bob).Should().BeFalse("the controller's next turn clears it");
    }
}
