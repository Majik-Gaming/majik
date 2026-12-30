using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Majik.Core.Rules;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Xunit;
using Majik.TestSupport;

namespace Majik.Core.Tests.CardData;

/// <summary>
/// Tests for Cursed Totem (Mirage, {2}).
///
/// CR 602.5 — "Activated abilities of creatures can't be activated."
/// CR 605.1a — mana abilities are activated abilities.
///
/// Symmetric global creature-side analogue of Stony Silence's artifact
/// suppression — both controllers' creatures are gated.
///
/// The restriction checks use the active game's store.
/// </summary>
[Collection(nameof(ActivatedAbilityRestrictionsCollection))]
public class CursedTotemTests : IDisposable
{
    private readonly TestGame _game = new();
    private Player _alice => _game.Alice;
    private Player _bob => _game.Bob;
    private readonly IDisposable _scope;

    public CursedTotemTests() => _scope = _game.Game.EnterScope();

    public void Dispose()
    {
        _scope.Dispose();
        _game.Dispose();
    }

    // -----------------------------------------------------------------------
    // Identity + dispatch
    // -----------------------------------------------------------------------

    [Fact]
    public void CursedTotem_IsArtifact_WithCorrectCost()
    {
        var card = (Artifact)_game.Game.CreateCard(_alice, "Cursed Totem");

        card.Name.Should().Be("Cursed Totem");
        card.ManaCost.Should().Be("{2}");
        card.HasType(CardType.Artifact).Should().BeTrue();
        card.Owner.Should().BeSameAs(_alice);
        card.Controller.Should().BeSameAs(_alice);
    }

    [Fact]
    public void NamedCardFactory_DispatchesCursedTotem()
    {
        var card = NamedCardFactory.Create("Cursed Totem", _alice);

        card.Name.Should().Be("Cursed Totem");
        card.HasType(CardType.Artifact).Should().BeTrue();
        card.Should().BeOfType<Artifact>();
    }

    // -----------------------------------------------------------------------
    // Printed static — global creature-activated suppression
    // -----------------------------------------------------------------------

    [Fact]
    public void Static_BlocksOpponentsCreatureActivatedAbility_OnceOnBattlefield()
    {
        var totem = (Artifact)_game.Game.CreateCard(_alice, "Cursed Totem");
        _game.Enter(_alice, totem);

        // Opponent's Walking Ballista — its {X} non-mana activated ability
        // must be suppressed. Walking Ballista is an Artifact Creature, so
        // it falls under Cursed Totem (creature type present), not just
        // Stony Silence.
        var ballista = _game.Game.CreateCard(_bob, "Walking Ballista");
        ballista.SetController(_bob);
        _game.Place(_bob, ballista);
        ballista.HasType(CardType.Creature).Should().BeTrue(
            "precondition — Walking Ballista is an artifact creature");

        var ping = new ActivatedAbility(ballista, _bob);
        ballista.AddAbility(ping);
        var action = new ActivateAbilityAction(ping, _bob);
        var validator = new ActionValidator();

        var result = validator.ValidateAction(action);

        result.IsValid.Should().BeFalse(
            "Cursed Totem blocks non-mana activated abilities of all creatures");
        result.Violation?.RuleNumber.Should().Be("602.5c");
    }

    [Fact]
    public void Static_AlsoBlocksOwnCreatureActivatedAbility_Symmetric()
    {
        // Cursed Totem is symmetric — Alice's own Walking Ballista is also
        // gated. This is the printed-text behaviour, matching Stony
        // Silence's global scope.
        var totem = (Artifact)_game.Game.CreateCard(_alice, "Cursed Totem");
        _game.Enter(_alice, totem);

        var ballista = _game.Game.CreateCard(_alice, "Walking Ballista");
        ballista.SetController(_alice);
        _game.Place(_alice, ballista);

        var ping = new ActivatedAbility(ballista, _alice);
        ballista.AddAbility(ping);
        var action = new ActivateAbilityAction(ping, _alice);

        new ActionValidator().ValidateAction(action).IsValid.Should().BeFalse(
            "Cursed Totem is symmetric — both players' creatures are gated");
    }

    [Fact]
    public void Static_BlocksManaAbilitiesThroughTheManaActivationCheck()
    {
        var totem = (Artifact)_game.Game.CreateCard(_alice, "Cursed Totem");
        _game.Enter(_alice, totem);

        var birds = new Creature("Birds of Paradise", "{G}", 0, 1);
        birds.SetOwner(_bob);
        birds.SetController(_bob);
        _game.Place(_bob, birds);
        var mana = new ManaAbility(birds, _bob, ManaCost.Parse("G"));

        ActivatedAbilityRestrictions.IsActivatedAbilityRestricted(
            new ManaAbilityShim(birds, _bob, mana))
            .Should().BeFalse("the ordinary activation check leaves mana abilities to their own check");
        ActivatedAbilityRestrictions.IsManaAbilityRestricted(mana)
            .Should().BeTrue("CR 605.1a: Cursed Totem stops mana abilities of creatures");
    }

    [Fact]
    public void Static_DoesNotBlockNonCreatureActivatedAbility_PithingNeedleArtifact()
    {
        // A non-creature artifact's activated ability (e.g. a vanilla
        // Pithing Needle shell) must NOT be suppressed by Cursed Totem —
        // its predicate matches only creature sources.
        var totem = (Artifact)_game.Game.CreateCard(_alice, "Cursed Totem");
        _game.Enter(_alice, totem);

        var needle = _game.Game.CreateCard(_bob, "Pithing Needle");
        needle.SetController(_bob);
        _game.Place(_bob, needle);
        needle.HasType(CardType.Artifact).Should().BeTrue();
        needle.HasType(CardType.Creature).Should().BeFalse(
            "precondition — Pithing Needle is a non-creature artifact");

        var ability = new ActivatedAbility(needle, _bob);
        needle.AddAbility(ability);
        var action = new ActivateAbilityAction(ability, _bob);

        new ActionValidator().ValidateAction(action).IsValid.Should().BeTrue(
            "Cursed Totem's predicate only matches creature sources");
    }

    [Fact]
    public void Static_LiftsWhenCursedTotemLeavesBattlefield()
    {
        var totem = (Artifact)_game.Game.CreateCard(_alice, "Cursed Totem");
        _game.Enter(_alice, totem);

        // Sanity — static is in effect against Bob's Ballista.
        var ballista = _game.Game.CreateCard(_bob, "Walking Ballista");
        ballista.SetController(_bob);
        _game.Place(_bob, ballista);
        var ping = new ActivatedAbility(ballista, _bob);
        ballista.AddAbility(ping);
        new ActionValidator().ValidateAction(new ActivateAbilityAction(ping, _bob))
            .IsValid.Should().BeFalse();

        // Cursed Totem leaves the battlefield.
        _game.Services.Zones.MoveCard(totem, ZoneType.Battlefield, ZoneType.Graveyard);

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
    /// equivalent helper in Stony Silence / Pithing Needle / Karn tests.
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
