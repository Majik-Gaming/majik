using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardData.Factories;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Services;
using Majik.Core.Zones;
using Xunit;
using MajikStack = Majik.Core.Stack.Stack;
using Majik.TestSupport;

namespace Majik.Core.Tests.CardData;

/// <summary>
/// Unit tests for <see cref="BloodghastFactory"/> (Zendikar, {1}{B}).
///
/// Covers:
///   - Card identity (name, Vampire Spirit, 2/1, {1}{B}, owner/controller).
///   - <see cref="NamedCardFactory"/> dispatch produces the same shape.
///   - The block judge enforces Bloodghast's printed restriction after cleanup (CR 509.1b).
///   - Landfall trigger in graveyard → card returns to battlefield when a
///     land enters under the controller's control.
///   - Landfall trigger does NOT fire when a land enters an opponent's
///     battlefield.
///   - Landfall trigger does NOT fire when Bloodghast is on the battlefield
///     (activeZones = Graveyard, CR 603.6d).
/// </summary>
public class BloodghastTests
{
    private readonly TestGame _game = new();
    private Player _alice => _game.Alice;
    private Player _bob => _game.Bob;

    // -----------------------------------------------------------------------
    // Card identity + dispatch
    // -----------------------------------------------------------------------

    [Fact]
    public void Bloodghast_Identity_VampireSpirit_2_1_AtCostBB()
    {
        var card = (Creature)_game.Game.CreateCard(_alice, "Bloodghast");

        card.Name.Should().Be("Bloodghast");
        card.ManaCost.Should().Be("{B}{B}");
        card.HasType(CardType.Creature).Should().BeTrue();
        card.HasSubtype(CardSubtype.Vampire).Should().BeTrue();
        card.HasSubtype(CardSubtype.Spirit).Should().BeTrue();
        card.BasePower.Should().Be(2);
        card.BaseToughness.Should().Be(1);
        card.Owner.Should().BeSameAs(_alice);
        card.Controller.Should().BeSameAs(_alice);
    }

    [Fact]
    public void Bloodghast_NamedCardFactory_DispatchesShape()
    {
        var card = NamedCardFactory.Create("Bloodghast", _alice);

        card.Should().BeOfType<Creature>();
        card.Name.Should().Be("Bloodghast");
        card.HasType(CardType.Creature).Should().BeTrue();
        card.HasSubtype(CardSubtype.Vampire).Should().BeTrue();
        card.HasSubtype(CardSubtype.Spirit).Should().BeTrue();
    }

    [Fact]
    public void Bloodghast_HasLandfallTrigger_AttachedToCard()
    {
        var card = (Creature)_game.Game.CreateCard(_alice, "Bloodghast");

        card.Abilities.OfType<TriggeredAbility>().Should().HaveCount(1,
            "one landfall trigger is attached in shape (CR 603.6d)");
    }

    // -----------------------------------------------------------------------
    // Can't block — CR 509.1b
    // -----------------------------------------------------------------------

    [Fact]
    public void Bloodghast_CantBlockBeforeOrAfterCleanup()
    {
        var card = (Permanent)_game.Place(_alice, "Bloodghast");
        var attacker = (Permanent)_game.Place(_bob, "Grizzly Bears");
        var effects = _game.Services.Effects;

        BlockLegality.CanBlock(card, attacker, out _).Should().BeFalse();
        effects.ExpireEndOfTurn();
        effects.Prune();
        BlockLegality.CanBlock(card, attacker, out _).Should().BeFalse();
    }

    // -----------------------------------------------------------------------
    // Landfall trigger — CR 603.6d (graveyard-resident)
    // -----------------------------------------------------------------------

    [Fact]
    public void LandfallTrigger_WhileInGraveyard_ReturnsToBattlefield_WhenControllerLandEnters()
    {
        var (zones, stack, triggers, _) = BuildEngine();

        // Place Bloodghast in Alice's graveyard.
        var card = (Creature)_game.Game.CreateCard(_alice, "Bloodghast");

        _game.Place(_alice, card, ZoneType.Graveyard);

        // Play a land from Alice's hand via ZoneService — publishes a
        // CardMovedEvent that the graveyard-resident trigger watches.
        var land = new Land("Forest", new[] { CardSupertype.Basic }, new[] { CardSubtype.Forest });
        land.SetController(_alice);
        _game.Place(_alice, land, ZoneType.Hand);

        zones.MoveCardTo(land, ZoneType.Battlefield, controller: _alice);

        // One trigger should be pending; resolve it.
        triggers.PendingCount.Should().Be(1, "landfall trigger queued for Bloodghast in graveyard");

        // Drain the pending trigger onto the stack and resolve it.
        triggers.PutPendingTriggersOnStack(activePlayer: _alice);
        var triggerOnStack = (TriggeredAbility)stack.Pop()!;
        _game.Script(_alice).QueueYesNo(true);
        triggerOnStack.Resolve();

        card.Zone.Should().Be(ZoneType.Battlefield,
            "Bloodghast returns from graveyard to battlefield on landfall (CR 603.6d)");
        _alice.Zones.Battlefield.GetCards().Should().Contain(card);
        _alice.Zones.Graveyard.GetCards().Should().NotContain(card);
    }

    [Fact]
    public void LandfallTrigger_DoesNotFire_WhenLandEntersOpponentsBattlefield()
    {
        var (zones, _, triggers, _) = BuildEngine();

        var card = (Creature)_game.Game.CreateCard(_alice, "Bloodghast");

        _game.Place(_alice, card, ZoneType.Graveyard);

        // Bob plays a land — should NOT trigger Alice's Bloodghast.
        var bobLand = new Land("Swamp", new[] { CardSupertype.Basic }, new[] { CardSubtype.Swamp });
        bobLand.SetController(_bob);
        _game.Place(_bob, bobLand, ZoneType.Hand);

        zones.MoveCardTo(bobLand, ZoneType.Battlefield, controller: _bob);

        triggers.PendingCount.Should().Be(0,
            "Bloodghast's landfall only triggers when a land enters under its controller's control");
        card.Zone.Should().Be(ZoneType.Graveyard, "Bloodghast stays in graveyard");
    }

    [Fact]
    public void LandfallTrigger_DoesNotFire_WhenBloodghastIsOnBattlefield()
    {
        var (zones, _, triggers, _) = BuildEngine();

        // Bloodghast is on the battlefield, NOT in the graveyard.
        var card = (Creature)_game.Game.CreateCard(_alice, "Bloodghast");

        _game.Place(_alice, card);

        var land = new Land("Forest", new[] { CardSupertype.Basic }, new[] { CardSubtype.Forest });
        land.SetController(_alice);
        _game.Place(_alice, land, ZoneType.Hand);

        zones.MoveCardTo(land, ZoneType.Battlefield, controller: _alice);

        triggers.PendingCount.Should().Be(0,
            "Bloodghast's graveyard-resident trigger (CR 603.6d) is only active while in the graveyard");
    }

    // -----------------------------------------------------------------------
    // Helpers
    // -----------------------------------------------------------------------

    private (ZoneService zones, MajikStack stack, TriggerManager triggers, ReplacementBus replacements) BuildEngine()
    {
        var rep = _game.Services.Replacements;
        var zones = _game.Services.Zones;
        var stack = _game.Services.Stack;
        var triggers = _game.Services.Triggers;
        return (zones, stack, triggers, rep);
    }
}
