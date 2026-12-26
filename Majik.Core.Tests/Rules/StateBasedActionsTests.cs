using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Rules;
using Majik.Core.Rules.Sba;
using Majik.Core.Services;
using Majik.Core.Zones;
using Moq;
using Xunit;
using Majik.TestSupport;

namespace Majik.Core.Tests.Rules;

/// <summary>
/// Unit tests for StateBasedActions service.
/// Tests player loss, creature death, and planeswalker death.
/// </summary>
public class StateBasedActionsTests
{
    private readonly TestGame _game = new();
    private readonly Mock<IEventBus> _eventBusMock = new();
    private ZoneService _zoneService => _game.Services.Zones;
    private StateBasedActions _sba => _game.Services.StateBasedActions;

    public StateBasedActionsTests()
    {
        // The game's own events, mirrored to the mock the tests verify.
        _game.Services.EventBus.Subscribe<PlayerLostEvent>(_eventBusMock.Object.Publish);
        _game.Services.EventBus.Subscribe<StateBasedActionExecutedEvent>(_eventBusMock.Object.Publish);
    }

    [Fact]
    public void CheckStateBasedActions_PlayerWithZeroLife_SetsHasLost()
    {
        // Arrange
        var player = _game.Alice;
        player.LoseLife(20);
        // CR 704.5a — LoseLife to 0 does NOT set HasLost; loss is the SBA.
        // The player is at 0 life but still in the game until SBAs run below.
        player.HasLost.Should().BeFalse();
        var players = new List<Player> { player };
        var cards = new List<ICard>();

        // Act
        _sba.CheckStateBasedActions(players, cards);

        // Assert
        player.HasLost.Should().BeTrue();
        _eventBusMock.Verify(x => x.Publish(It.IsAny<PlayerLostEvent>()), Times.Once);
        _eventBusMock.Verify(x => x.Publish(It.IsAny<StateBasedActionExecutedEvent>()), Times.Once);
    }

    [Fact]
    public void CheckStateBasedActions_PlayerWithNegativeLife_SetsHasLost()
    {
        // Arrange
        var player = _game.Alice;
        player.LoseLife(25);
        var players = new List<Player> { player };
        var cards = new List<ICard>();

        // Act
        _sba.CheckStateBasedActions(players, cards);

        // Assert
        player.HasLost.Should().BeTrue();
    }

    [Fact]
    public void CheckStateBasedActions_PlayerWithPositiveLife_DoesNotLose()
    {
        // Arrange
        var player = _game.Alice;
        var players = new List<Player> { player };
        var cards = new List<ICard>();

        // Act
        _sba.CheckStateBasedActions(players, cards);

        // Assert
        player.HasLost.Should().BeFalse();
    }

    [Fact]
    public void CheckStateBasedActions_DeadCreature_MovesToGraveyard()
    {
        // Arrange
        var player = _game.Alice;
        var creature = new Creature("Grizzly Bears", "1G", 2, 2) { Owner = player, Controller = player };
        _game.Enter(player, creature);
        creature.TakeDamage(2);
        var players = new List<Player> { player };
        var cards = new List<ICard> { creature };

        // Act
        _sba.CheckStateBasedActions(players, cards);

        // Assert
        creature.Zone.Should().Be(ZoneType.Graveyard);
        _eventBusMock.Verify(x => x.Publish(It.IsAny<StateBasedActionExecutedEvent>()), Times.Once);
    }

    [Fact]
    public void CheckStateBasedActions_DeadPlaneswalker_MovesToGraveyard()
    {
        // Arrange
        var player = _game.Alice;
        var planeswalker = new Planeswalker("Jace", "2UU", 3) { Owner = player, Controller = player };
        _game.Enter(player, planeswalker);
        planeswalker.RemoveLoyalty(3);
        var players = new List<Player> { player };
        var cards = new List<ICard> { planeswalker };

        // Act
        _sba.CheckStateBasedActions(players, cards);

        // Assert
        planeswalker.Zone.Should().Be(ZoneType.Graveyard);
        _eventBusMock.Verify(x => x.Publish(It.IsAny<StateBasedActionExecutedEvent>()), Times.Once);
    }

    [Fact]
    public void CheckStateBasedActions_NullPlayers_DoesNothing()
    {
        // Arrange
        var cards = new List<ICard>();

        // Act
        _sba.CheckStateBasedActions(null!, cards);

        // Assert
        // Should not throw
    }

    [Fact]
    public void CheckStateBasedActions_NullCards_DoesNothing()
    {
        // Arrange
        var players = new List<Player> { _game.Alice };

        // Act
        _sba.CheckStateBasedActions(players, null!);

        // Assert
        // Should not throw
    }

    // --- PLAN 05: SBA shared projection / gated rebuild correctness ---

    [Fact]
    public void CheckStateBasedActions_NextPassSeesCommittedActions()
    {
        // CR 704.3: even the check that runs after discovery of a move still
        // reads the original battlefield. Only the next pass sees the move.
        var alice = _game.Alice;
        var doomed = _game.Place(alice, new Creature("Doomed", "1G", 2, 2));

        var recorder = new ZoneRecorderCheck(doomed);
        var destroyer = new OneShotMoveCheck(doomed);

        var sba = new StateBasedActions(
            _game.Services.EventBus,
            _zoneService,
            checks: new IStateBasedActionCheck[] { destroyer, recorder });

        sba.CheckStateBasedActions(
            new List<Player> { alice },
            new List<ICard> { doomed });

        recorder.Seen.Should().Equal(true, false);
    }

    [Fact]
    public void CheckStateBasedActions_QuiescentPass_DoesNotRebuildProjection()
    {
        // When no check moves a card, the shared projection is reused across
        // the (single) settling pass — the creature object identity returned
        // by ctx.Permanents stays stable.
        var alice = _game.Alice;
        var bear = _game.Place(alice, new Creature("Bear", "1G", 2, 2));

        var recorder = new ZoneRecorderCheck(bear);
        var sba = new StateBasedActions(
            _game.Services.EventBus,
            _zoneService,
            checks: new IStateBasedActionCheck[] { recorder });

        sba.CheckStateBasedActions(
            new List<Player> { alice },
            new List<ICard> { bear });

        // Single quiescent pass → recorded exactly once, on battlefield.
        recorder.Seen.Should().Equal(true);
    }

    private sealed class OneShotMoveCheck(Permanent card) : IStateBasedActionCheck
    {
        public string Name => "OneShotMove";

        public void Find(SbaContext context)
        {
            if (card.Zone == ZoneType.Battlefield)
                context.Add(new SendToGraveyard(new(card), card.Name));
        }
    }

    /// <summary>Test check: records, each pass, the zone of a tracked creature
    /// as seen through the shared <see cref="SbaContext.Permanents"/> projection.
    /// Never reports a change (so it does not drive the loop itself).</summary>
    private sealed class ZoneRecorderCheck : IStateBasedActionCheck
    {
        private readonly Creature _tracked;
        public List<bool> Seen { get; } = new();

        public ZoneRecorderCheck(Creature tracked) { _tracked = tracked; }
        public string Name => "ZoneRecorder";

        public void Find(SbaContext context) => Seen.Add(context.Permanents.Contains(_tracked));
    }
}
