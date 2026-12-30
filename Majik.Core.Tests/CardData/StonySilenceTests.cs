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
/// Tests for Stony Silence (Return to Ravnica, {1}{W}).
///
/// CR 602.5 — "Activated abilities of artifacts can't be activated."
/// CR 605.1a — mana abilities are activated abilities.
///
/// Symmetric global variant of Karn the Great Creator's opponent-only
/// artifact-activated suppression — both controllers' artifacts are gated.
///
/// The restriction checks use the active game's store.
/// </summary>
[Collection(nameof(ActivatedAbilityRestrictionsCollection))]
public class StonySilenceTests : IDisposable
{
    private readonly TestGame _game = new();
    private readonly IDisposable _scope;
    private Player _alice => _game.Alice;
    private Player _bob => _game.Bob;

    public StonySilenceTests() => _scope = _game.Game.EnterScope();

    public void Dispose()
    {
        _scope.Dispose();
        _game.Dispose();
    }

    // -----------------------------------------------------------------------
    // Identity + dispatch
    // -----------------------------------------------------------------------

    [Fact]
    public void StonySilence_IsEnchantment_WithCorrectCost()
    {
        var card = (Enchantment)NamedCardFactory.Create("Stony Silence", _alice);

        card.Name.Should().Be("Stony Silence");
        card.ManaCost.Should().Be("{1}{W}");
        card.HasType(CardType.Enchantment).Should().BeTrue();
        card.Owner.Should().BeSameAs(_alice);
        card.Controller.Should().BeSameAs(_alice);
    }

    [Fact]
    public void NamedCardFactory_DispatchesStonySilence()
    {
        var card = NamedCardFactory.Create("Stony Silence", _alice);

        card.Name.Should().Be("Stony Silence");
        card.HasType(CardType.Enchantment).Should().BeTrue();
        card.Should().BeOfType<Enchantment>();
    }

    // -----------------------------------------------------------------------
    // Printed static — global artifact-activated suppression
    // -----------------------------------------------------------------------

    [Fact]
    public void Static_BlocksOpponentsArtifactActivatedAbility_OnceOnBattlefield()
    {
        var silence = _game.Place(_alice, "Stony Silence");

        // Opponent's Walking Ballista — its {X} non-mana activated ability
        // must be suppressed.
        var ballista = _game.Place(_bob, "Walking Ballista");

        var ping = new ActivatedAbility(ballista, _bob);
        ballista.AddAbility(ping);
        var action = new ActivateAbilityAction(ping, _bob);
        var validator = new ActionValidator();

        var result = validator.ValidateAction(action);

        result.IsValid.Should().BeFalse(
            "Stony Silence blocks non-mana activated abilities of all artifacts");
        result.Violation?.RuleNumber.Should().Be("602.5c");
    }

    [Fact]
    public void Static_AlsoBlocksOwnArtifactActivatedAbility_Symmetric()
    {
        // Stony Silence is symmetric — Alice's own Walking Ballista is also
        // gated. This is the printed-text behaviour and the key difference
        // versus Karn the Great Creator's opponent-only static.
        var silence = _game.Place(_alice, "Stony Silence");

        var ballista = _game.Place(_alice, "Walking Ballista");

        var ping = new ActivatedAbility(ballista, _alice);
        ballista.AddAbility(ping);
        var action = new ActivateAbilityAction(ping, _alice);

        new ActionValidator().ValidateAction(action).IsValid.Should().BeFalse(
            "Stony Silence is symmetric — both players' artifacts are gated");
    }

    [Fact]
    public void Static_BlocksManaAbilitiesThroughTheManaActivationCheck()
    {
        var silence = _game.Place(_alice, "Stony Silence");

        var moxOpal = _game.Place(_bob, new Artifact("Mox Opal", "{0}"));
        var mana = new ManaAbility(moxOpal, _bob, ManaCost.Parse("W"));

        ActivatedAbilityRestrictions.IsActivatedAbilityRestricted(
            new ManaAbilityShim(moxOpal, _bob, mana))
            .Should().BeFalse("the ordinary activation check leaves mana abilities to their own check");
        ActivatedAbilityRestrictions.IsManaAbilityRestricted(mana)
            .Should().BeTrue("CR 605.1a: Stony Silence stops mana abilities of artifacts");
    }

    [Fact]
    public void Static_DoesNotBlockNonArtifactActivatedAbility_LurrusCreature()
    {
        // Lurrus of the Dream-Den is a creature, not an artifact. Its
        // activated ability (the engine's stand-in here — a plain
        // ActivatedAbility on the card) must NOT be suppressed.
        var silence = _game.Place(_alice, "Stony Silence");

        var lurrus = _game.Place(_bob, "Lurrus of the Dream-Den");
        lurrus.HasType(CardType.Creature).Should().BeTrue();
        lurrus.HasType(CardType.Artifact).Should().BeFalse(
            "precondition — Lurrus is a creature, not an artifact");

        var ability = new ActivatedAbility(lurrus, _bob);
        lurrus.AddAbility(ability);
        var action = new ActivateAbilityAction(ability, _bob);

        new ActionValidator().ValidateAction(action).IsValid.Should().BeTrue(
            "Stony Silence's predicate only matches artifact sources");
    }

    [Fact]
    public void Static_LiftsWhenStonySilenceLeavesBattlefield()
    {
        var silence = _game.Place(_alice, "Stony Silence");

        // Sanity — static is in effect against Bob's Ballista.
        var ballista = _game.Place(_bob, "Walking Ballista");
        var ping = new ActivatedAbility(ballista, _bob);
        ballista.AddAbility(ping);
        new ActionValidator().ValidateAction(new ActivateAbilityAction(ping, _bob))
            .IsValid.Should().BeFalse();

        // Stony Silence leaves the battlefield.
        _game.Leave(silence, ZoneType.Graveyard);

        // Activation legal again.
        new ActionValidator().ValidateAction(new ActivateAbilityAction(ping, _bob))
            .IsValid.Should().BeTrue("LTB removes the predicate registration");
    }

    // -----------------------------------------------------------------------
    // Helpers
    // -----------------------------------------------------------------------

    /// <summary>
    /// Test-only shim — exposes a mana ability through the
    /// <see cref="IActivatedAbility"/> shape so the registry's defensive
    /// IManaAbility check can be exercised end-to-end. Mirrors the
    /// equivalent helper in Pithing Needle / Karn tests.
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
