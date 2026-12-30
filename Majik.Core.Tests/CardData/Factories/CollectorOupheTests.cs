using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.TestSupport;
using Majik.Core.Players;
using Majik.Core.Rules;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Tests.CardData.Factories;

/// <summary>
/// Tests for Collector Ouphe (Modern Horizons, {1}{G}).
///
/// Creature — Ouphe 2/2.
/// CR 602.5 — "Activated abilities of artifacts can't be activated."
/// CR 605.1a — mana abilities are activated abilities.
///
/// Functional reprint of Stony Silence on a creature body — the suppression
/// is the identical symmetric, global artifact-activated gate.
///
/// The restriction checks use the active game's store.
/// </summary>
[Collection(nameof(ActivatedAbilityRestrictionsCollection))]
public class CollectorOupheTests : IDisposable
{
    private readonly TestGame _game = new();
    private readonly IDisposable _scope;
    private Player _alice => _game.Alice;
    private Player _bob => _game.Bob;

    public CollectorOupheTests() => _scope = _game.Game.EnterScope();

    public void Dispose()
    {
        _scope.Dispose();
        _game.Dispose();
    }

    // -----------------------------------------------------------------------
    // Identity + dispatch
    // -----------------------------------------------------------------------

    [Fact]
    public void CollectorOuphe_IsCreature_WithCorrectCostAndStats()
    {
        var card = (Creature)NamedCardFactory.Create("Collector Ouphe", _alice);

        card.Name.Should().Be("Collector Ouphe");
        card.ManaCost.Should().Be("{1}{G}");
        card.HasType(CardType.Creature).Should().BeTrue();
        card.HasType(CardType.Artifact).Should().BeFalse();
        card.Power.Should().Be(2);
        card.Toughness.Should().Be(2);
        card.Owner.Should().BeSameAs(_alice);
        card.Controller.Should().BeSameAs(_alice);
    }

    [Fact]
    public void NamedCardFactory_DispatchesCollectorOuphe()
    {
        var card = NamedCardFactory.Create("Collector Ouphe", _alice);

        card.Name.Should().Be("Collector Ouphe");
        card.HasType(CardType.Creature).Should().BeTrue();
        card.Should().BeOfType<Creature>();
    }

    // -----------------------------------------------------------------------
    // Printed static — global artifact-activated suppression (CR 602.5c)
    // -----------------------------------------------------------------------

    [Fact]
    public void Static_BlocksOpponentsArtifactActivatedAbility_OnceOnBattlefield()
    {
        var ouphe = _game.Place(_alice, "Collector Ouphe");

        var ballista = _game.Place(_bob, "Walking Ballista");

        var ping = new ActivatedAbility(ballista, _bob);
        ballista.AddAbility(ping);
        var action = new ActivateAbilityAction(ping, _bob);

        var result = new ActionValidator().ValidateAction(action);

        result.IsValid.Should().BeFalse(
            "Collector Ouphe blocks non-mana activated abilities of all artifacts");
        result.Violation?.RuleNumber.Should().Be("602.5c");
    }

    [Fact]
    public void Static_AlsoBlocksOwnArtifactActivatedAbility_Symmetric()
    {
        // Collector Ouphe is symmetric — Alice's own artifact is also gated.
        var ouphe = _game.Place(_alice, "Collector Ouphe");

        var ballista = _game.Place(_alice, "Walking Ballista");

        var ping = new ActivatedAbility(ballista, _alice);
        ballista.AddAbility(ping);
        var action = new ActivateAbilityAction(ping, _alice);

        new ActionValidator().ValidateAction(action).IsValid.Should().BeFalse(
            "Collector Ouphe is symmetric — both players' artifacts are gated");
    }

    [Fact]
    public void Static_BlocksManaAbilitiesThroughTheManaActivationCheck()
    {
        var ouphe = _game.Place(_alice, "Collector Ouphe");

        var moxOpal = _game.Place(_bob, new Artifact("Mox Opal", "{0}"));
        var mana = new ManaAbility(moxOpal, _bob, ManaCost.Parse("W"));

        ActivatedAbilityRestrictions.IsActivatedAbilityRestricted(
            new ManaAbilityShim(moxOpal, _bob, mana))
            .Should().BeFalse("the ordinary activation check leaves mana abilities to their own check");
        ActivatedAbilityRestrictions.IsManaAbilityRestricted(mana)
            .Should().BeTrue("CR 605.1a: Collector Ouphe stops mana abilities of artifacts");
    }

    [Fact]
    public void Static_DoesNotBlockNonArtifactActivatedAbility()
    {
        var ouphe = _game.Place(_alice, "Collector Ouphe");

        // A non-artifact creature's activated ability must NOT be suppressed.
        var lurrus = _game.Place(_bob, "Lurrus of the Dream-Den");
        lurrus.HasType(CardType.Artifact).Should().BeFalse(
            "precondition — the source is not an artifact");

        var ability = new ActivatedAbility(lurrus, _bob);
        lurrus.AddAbility(ability);
        var action = new ActivateAbilityAction(ability, _bob);

        new ActionValidator().ValidateAction(action).IsValid.Should().BeTrue(
            "Collector Ouphe's predicate only matches artifact sources");
    }

    [Fact]
    public void Static_LiftsWhenCollectorOupheLeavesBattlefield()
    {
        var ouphe = _game.Place(_alice, "Collector Ouphe");

        var ballista = _game.Place(_bob, "Walking Ballista");
        var ping = new ActivatedAbility(ballista, _bob);
        ballista.AddAbility(ping);
        new ActionValidator().ValidateAction(new ActivateAbilityAction(ping, _bob))
            .IsValid.Should().BeFalse("sanity — static is in effect");

        // Collector Ouphe dies / leaves the battlefield.
        _game.Leave(ouphe, ZoneType.Graveyard);

        new ActionValidator().ValidateAction(new ActivateAbilityAction(ping, _bob))
            .IsValid.Should().BeTrue("LTB removes the predicate registration");
    }

    // -----------------------------------------------------------------------
    // Helpers
    // -----------------------------------------------------------------------

    /// <summary>
    /// Test-only shim — exposes a mana ability through the
    /// <see cref="IActivatedAbility"/> shape so the registry's CR 605.1a
    /// IManaAbility short-circuit is exercised. Mirrors the helper in
    /// StonySilenceTests.
    /// </summary>
    private sealed class ManaAbilityShim : ActivatedAbility, IManaAbility
    {
        private readonly IManaAbility _inner;

        public ManaAbilityShim(ICard source, Player controller, IManaAbility inner)
            : base(source, controller)
        {
            _inner = inner;
        }

        object IManaAbility.Source => _inner.Source;
        Player IManaAbility.Controller => _inner.Controller;
        ManaCost IManaAbility.ManaGenerated => _inner.ManaGenerated;
        bool IManaAbility.CanActivate() => _inner.CanActivate();
        ManaCost IManaAbility.Activate() => _inner.Activate();
    }
}
