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

namespace Majik.Core.Tests.CardData;

/// <summary>
/// Tests for Null Rod (Weatherlight, {2}).
///
/// CR 602.5 — "Activated abilities of artifacts can't be activated."
/// CR 605.1a — mana abilities are activated abilities.
///
/// Null Rod is a functional copy of Stony Silence printed as an Artifact
/// rather than an Enchantment. The static-effect behaviour is shared
/// (a shared activation restriction); these tests
/// lock in the artifact-card-shape end of the pair plus a regression that
/// confirms Null Rod's own static survives its own artifact-ness (CR 113.6).
///
/// The restriction checks use the active game's store.
/// </summary>
[Collection(nameof(ActivatedAbilityRestrictionsCollection))]
public class NullRodTests : IDisposable
{
    private readonly TestGame _game = new();
    private readonly IDisposable _scope;
    private Player _alice => _game.Alice;
    private Player _bob => _game.Bob;

    public NullRodTests() => _scope = _game.Game.EnterScope();

    public void Dispose()
    {
        _scope.Dispose();
        _game.Dispose();
    }

    // -----------------------------------------------------------------------
    // Identity + dispatch
    // -----------------------------------------------------------------------

    [Fact]
    public void NullRod_IsArtifact_WithCorrectCost()
    {
        var card = (Artifact)NamedCardFactory.Create("Null Rod", _alice);

        card.Name.Should().Be("Null Rod");
        card.ManaCost.Should().Be("{2}");
        card.HasType(CardType.Artifact).Should().BeTrue();
        card.HasType(CardType.Enchantment).Should().BeFalse(
            "Null Rod is the artifact half of the Null Rod / Stony Silence pair");
        card.Owner.Should().BeSameAs(_alice);
        card.Controller.Should().BeSameAs(_alice);
    }

    [Fact]
    public void NamedCardFactory_DispatchesNullRod()
    {
        var card = NamedCardFactory.Create("Null Rod", _alice);

        card.Name.Should().Be("Null Rod");
        card.HasType(CardType.Artifact).Should().BeTrue();
        card.Should().BeOfType<Artifact>();
    }

    // -----------------------------------------------------------------------
    // Printed static — global artifact-activated suppression
    // -----------------------------------------------------------------------

    [Fact]
    public void Static_BlocksOpponentsArtifactActivatedAbility_OnceOnBattlefield()
    {
        var rod = _game.Place(_alice, "Null Rod");

        var ballista = _game.Place(_bob, "Walking Ballista");

        var ping = new ActivatedAbility(ballista, _bob);
        ballista.AddAbility(ping);
        var action = new ActivateAbilityAction(ping, _bob);
        var validator = new ActionValidator();

        var result = validator.ValidateAction(action);

        result.IsValid.Should().BeFalse(
            "Null Rod blocks non-mana activated abilities of all artifacts");
        result.Violation?.RuleNumber.Should().Be("602.5c");
    }

    [Fact]
    public void Static_AlsoBlocksOwnArtifactActivatedAbility_Symmetric()
    {
        // Null Rod is symmetric — Alice's own Walking Ballista is also
        // gated. This is the printed-text behaviour, identical to Stony
        // Silence.
        var rod = _game.Place(_alice, "Null Rod");

        var ballista = _game.Place(_alice, "Walking Ballista");

        var ping = new ActivatedAbility(ballista, _alice);
        ballista.AddAbility(ping);
        var action = new ActivateAbilityAction(ping, _alice);

        new ActionValidator().ValidateAction(action).IsValid.Should().BeFalse(
            "Null Rod is symmetric — both players' artifacts are gated");
    }

    [Fact]
    public void Static_BlocksManaAbilitiesThroughTheManaActivationCheck()
    {
        var rod = _game.Place(_alice, "Null Rod");

        var moxOpal = _game.Place(_bob, new Artifact("Mox Opal", "{0}"));
        var mana = new ManaAbility(moxOpal, _bob, ManaCost.Parse("W"));

        ActivatedAbilityRestrictions.IsActivatedAbilityRestricted(
            new ManaAbilityShim(moxOpal, _bob, mana))
            .Should().BeFalse("the ordinary activation check leaves mana abilities to their own check");
        ActivatedAbilityRestrictions.IsManaAbilityRestricted(mana)
            .Should().BeTrue("CR 605.1a: Null Rod stops mana abilities of artifacts");
    }

    [Fact]
    public void Static_DoesNotBlockNonArtifactActivatedAbility()
    {
        // Lurrus is a creature, not an artifact. Its activated ability must
        // NOT be suppressed.
        var rod = _game.Place(_alice, "Null Rod");

        var lurrus = _game.Place(_bob, "Lurrus of the Dream-Den");
        lurrus.HasType(CardType.Creature).Should().BeTrue();
        lurrus.HasType(CardType.Artifact).Should().BeFalse(
            "precondition — Lurrus is a creature, not an artifact");

        var ability = new ActivatedAbility(lurrus, _bob);
        lurrus.AddAbility(ability);
        var action = new ActivateAbilityAction(ability, _bob);

        new ActionValidator().ValidateAction(action).IsValid.Should().BeTrue(
            "Null Rod's predicate only matches artifact sources");
    }

    [Fact]
    public void Static_LiftsWhenNullRodLeavesBattlefield()
    {
        var rod = _game.Place(_alice, "Null Rod");

        var ballista = _game.Place(_bob, "Walking Ballista");
        var ping = new ActivatedAbility(ballista, _bob);
        ballista.AddAbility(ping);
        new ActionValidator().ValidateAction(new ActivateAbilityAction(ping, _bob))
            .IsValid.Should().BeFalse();

        _game.Leave(rod, ZoneType.Graveyard);

        new ActionValidator().ValidateAction(new ActivateAbilityAction(ping, _bob))
            .IsValid.Should().BeTrue("LTB removes the predicate registration");
    }

    [Fact]
    public void Static_DoesNotSelfSuppress_NullRodIsArtifactButStaticIsNotActivated()
    {
        // Regression — Null Rod is itself an artifact, but its printed
        // static is a static ability (not an activated ability), so
        // CR 113.6 / 602.5c doesn't cause Null Rod to suppress its own
        // existence. We don't ship any activated abilities on Null Rod,
        // so the simplest check is that wiring the static against Null
        // Rod's own card object does not cause an immediate stack
        // overflow / infinite recursion during Attach().
        var rod = _game.Place(_alice, "Null Rod");

        rod.Abilities.OfType<ActivatedAbility>().Should().BeEmpty(
            "Null Rod has no activated abilities — only the printed static.");
    }

    // -----------------------------------------------------------------------
    // Helpers
    // -----------------------------------------------------------------------

    /// <summary>
    /// Test-only shim — exposes a mana ability through the
    /// <see cref="IActivatedAbility"/> shape so the registry's defensive
    /// IManaAbility check can be exercised end-to-end. Mirrors the
    /// equivalent helper in the Stony Silence / Pithing Needle / Karn
    /// tests.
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
