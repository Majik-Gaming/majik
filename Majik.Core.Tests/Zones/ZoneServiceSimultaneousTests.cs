using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Decisions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Primitives;
using Majik.Core.Services;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Zones;

/// <summary>
/// #5293 — <see cref="ZoneService.MoveCardsTo"/> and
/// <see cref="ZoneService.Simultaneously"/>: cards that move at the same time
/// are one event (CR 704.3, 603.10a, 613.7m). A move made alone is a batch of
/// one and is announced as before.
/// </summary>
public sealed class ZoneServiceSimultaneousTests
{
    private readonly TestGame _game = new();

    private List<Permanent> Bears(int n) =>
        Enumerable.Range(0, n).Select(_ => (Permanent)_game.Place(_game.Alice, "Grizzly Bears", ZoneType.Battlefield)).ToList();

    [Fact]
    public void MoveCardsTo_AnnouncesEachMove_AsOneEvent_ThenTheBatch()
    {
        var bears = Bears(3);
        var moved = _game.Record<CardMovedEvent>();
        var together = _game.Record<CardsMovedTogetherEvent>();

        _game.Services.Zones.MoveCardsTo(bears.Select(b => new ZoneMove(b, ZoneType.Graveyard)).ToList());

        bears.Should().OnlyContain(b => b.Zone == ZoneType.Graveyard);
        moved.Should().HaveCount(3);
        moved.Select(m => m.Simultaneous).Distinct().Should().ContainSingle().Which.Should().NotBeNull();
        together.Should().ContainSingle().Which.Moves.Moves.Should().Equal(moved);
    }

    /// <summary>#5516 — an event is prepared as a whole: an awaited move that would join
    /// moves already waiting is refused by name, and those moves are still made.</summary>
    [Fact]
    public async Task AnAwaitedMove_CannotJoinASynchronousEvent()
    {
        var bears = Bears(2);
        using (_game.Services.Zones.Simultaneously())
        {
            _game.Services.Zones.MoveCardTo(bears[0], ZoneType.Graveyard);
            var mixed = async () => await _game.Services.Zones.MoveCardsToAsync(
                [new ZoneMove(bears[1], ZoneType.Graveyard)], Majik.Core.Abilities.ResolutionContext.Legacy);
            await mixed.Should().ThrowAsync<InvalidOperationException>().WithMessage("*MoveCardsToAsync*CR 101.4*");
        }
        bears[0].Zone.Should().Be(ZoneType.Graveyard);
        bears[1].Zone.Should().Be(ZoneType.Battlefield);
    }

    [Fact]
    public void InsideTheScope_NothingMoves_UntilItEnds()
    {
        var bears = Bears(2);
        using (_game.Services.Zones.Simultaneously())
        {
            _game.Services.Zones.MoveCardTo(bears[0], ZoneType.Graveyard);
            _game.Services.Zones.MoveCardTo(bears[1], ZoneType.Exile);
            bears.Should().OnlyContain(b => b.Zone == ZoneType.Battlefield, "the moves are made together when the scope ends");
        }

        bears[0].Zone.Should().Be(ZoneType.Graveyard);
        bears[1].Zone.Should().Be(ZoneType.Exile);
    }

    [Fact]
    public void ACardMovedTwiceInOneEvent_MovesOnce_TheFirstMoveStanding()
    {
        var bear = Bears(1)[0];
        var moved = _game.Record<CardMovedEvent>();

        using (_game.Services.Zones.Simultaneously())
        {
            _game.Services.Zones.MoveCardTo(bear, ZoneType.Graveyard);
            _game.Services.Zones.MoveCardTo(bear, ZoneType.Exile);
        }

        bear.Zone.Should().Be(ZoneType.Graveyard);
        moved.Should().ContainSingle().Which.Simultaneous.Should().BeNull("one move is a batch of one");
    }

    /// <summary>CR 400.7, 704.3 — a card already moving in the event is not
    /// offered to the replacement effects again: a replacement with a side
    /// effect (a token, a prompt) applies once.</summary>
    [Fact]
    public void ACardMovedTwiceInOneEvent_IsOfferedToTheReplacementsOnce()
    {
        var bear = Bears(1)[0];
        var applied = 0;
        _game.Services.Replacements.Register<ZoneMoveIntent>(new LambdaReplacement<ZoneMoveIntent>(
            (i, _) => ReferenceEquals(i.Card, bear) && i.FromZone == ZoneType.Battlefield,
            (i, _) => { applied++; return i; }));

        using (_game.Services.Zones.Simultaneously())
        {
            _game.Services.Zones.MoveCardTo(bear, ZoneType.Graveyard);
            _game.Services.Zones.MoveCardTo(bear, ZoneType.Graveyard);
        }

        bear.Zone.Should().Be(ZoneType.Graveyard);
        applied.Should().Be(1, "the second move of a card already moving is not made, so nothing replaces it");
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void AFaceDownEntryAndADirectMoveShareOnePhysicalCard(bool manifestFirst, bool priest)
    {
        var zones = _game.Services.Zones;
        var top = _game.Place(_game.Alice, "Forest", ZoneType.Library);
        if (priest) _game.Place(_game.Bob, "Containment Priest");
        var moved = _game.Record<CardMovedEvent>();

        using (zones.Simultaneously())
        {
            if (manifestFirst) ManifestEffect.Resolve(_game.Alice, zones);
            zones.MoveCardTo(top, ZoneType.Graveyard);
            if (!manifestFirst) ManifestEffect.Resolve(_game.Alice, zones);
        }

        var occurrence = Assert.Single(moved);
        occurrence.FromZone.Should().Be(ZoneType.Library);
        if (manifestFirst && !priest)
        {
            var wrapper = _game.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Where(p => p.IsFaceDown).Should().ContainSingle().Which;
            SeatCardView.RepresentedCard(wrapper).Should().BeSameAs(top);
            occurrence.Card.Should().BeSameAs(wrapper);
            occurrence.ToZone.Should().Be(ZoneType.Battlefield);
            _game.Alice.Zones.Exile.GetCards().Should().BeEmpty();
            _game.Alice.Zones.Graveyard.GetCards().Should().BeEmpty();
        }
        else
        {
            var destination = manifestFirst ? ZoneType.Exile : ZoneType.Graveyard;
            occurrence.Card.Should().BeSameAs(top);
            occurrence.ToZone.Should().Be(destination);
            _game.Alice.Zones.GetZone(destination).GetCards().Should().ContainSingle().Which.Should().BeSameAs(top);
            _game.Alice.Zones.GetZone(manifestFirst ? ZoneType.Graveyard : ZoneType.Exile).GetCards().Should().BeEmpty();
            _game.Alice.Zones.Battlefield.GetCards().Should().BeEmpty();
        }
    }

    [Fact]
    public async Task AnAwaitedEventDoesNotPrepareASecondMoveOfTheCardAsAFaceDownEntry()
    {
        var zones = _game.Services.Zones;
        var top = _game.Place(_game.Alice, "Forest", ZoneType.Library);
        var other = Bears(1)[0];
        _game.Place(_game.Bob, "Containment Priest");
        _game.Services.Replacements.Register<ZoneMoveIntent>(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => move.Card == other && move.ToZone == ZoneType.Exile,
            (move, _) =>
            {
                ManifestEffect.Resolve(_game.Alice, zones);
                return move;
            }));
        var moved = _game.Record<CardMovedEvent>();

        await zones.MoveCardsToAsync([new(top, ZoneType.Graveyard), new(other, ZoneType.Exile)],
            Majik.Core.Abilities.ResolutionContext.Legacy);

        Assert.Single(moved, move => move.Card == top).ToZone.Should().Be(ZoneType.Graveyard);
        _game.Alice.Zones.Graveyard.GetCards().Should().ContainSingle().Which.Should().BeSameAs(top);
        _game.Alice.Zones.Exile.GetCards().Should().ContainSingle().Which.Should().BeSameAs(other);
        _game.Alice.Zones.Battlefield.GetCards().Should().BeEmpty();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AFaceDownEntryHoldsItsCardWhileReplacementsRun(bool priest)
    {
        var zones = _game.Services.Zones;
        var forest = _game.Place(_game.Alice, "Forest", ZoneType.Library);
        var island = _game.Place(_game.Alice, "Island", ZoneType.Library);
        if (priest) _game.Place(_game.Bob, "Containment Priest");
        var destination = priest ? ZoneType.Exile : ZoneType.Battlefield;
        var attempted = false;
        _game.Services.Replacements.Register<ZoneMoveIntent>(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => move.Card is ManifestedCreature && move.ToZone == destination,
            (move, _) => { attempted = true; Fx.Mill(_game.Alice, 1); return move; }, oneShot: true));
        var moved = _game.Record<CardMovedEvent>();

        var wrapper = ManifestEffect.Resolve(_game.Alice, zones);

        attempted.Should().BeTrue();
        var occurrence = Assert.Single(moved);
        occurrence.FromZone.Should().Be(ZoneType.Library);
        occurrence.ToZone.Should().Be(destination);
        occurrence.Card.Should().BeSameAs(priest ? forest : wrapper);
        _game.Alice.Zones.Library.GetCards().Should().ContainSingle().Which.Should().BeSameAs(island);
        _game.Alice.Zones.Graveyard.GetCards().Should().BeEmpty();
        _game.Alice.Zones.GetZone(destination).GetCards().Should().ContainSingle().Which.Should().BeSameAs(occurrence.Card);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ADirectExileCannotTakeTheCardOfAPendingFaceDownEntry(bool priest)
    {
        var zones = _game.Services.Zones;
        var forest = _game.Place(_game.Alice, "Forest", ZoneType.Library);
        if (priest) _game.Place(_game.Bob, "Containment Priest");
        var moved = _game.Record<CardMovedEvent>();
        Permanent? wrapper;

        using (zones.Simultaneously())
        {
            wrapper = ManifestEffect.Resolve(_game.Alice, zones);
            Fx.MoveToExile(forest);
            forest.Zone.Should().Be(ZoneType.Library);
            _game.Alice.Zones.Library.GetCards().Should().ContainSingle().Which.Should().BeSameAs(forest);
        }

        var occurrence = Assert.Single(moved);
        occurrence.FromZone.Should().Be(ZoneType.Library);
        occurrence.ToZone.Should().Be(priest ? ZoneType.Exile : ZoneType.Battlefield);
        occurrence.Card.Should().BeSameAs(priest ? forest : wrapper);
        _game.Alice.Zones.Library.GetCards().Should().BeEmpty();
        _game.Alice.Zones.Exile.GetCards().Should().HaveCount(priest ? 1 : 0);
        _game.Alice.Zones.Battlefield.GetCards().Should().HaveCount(priest ? 0 : 1);
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, false, false)]
    [InlineData(true, true, false)]
    [InlineData(false, false, true)]
    [InlineData(true, false, true)]
    [InlineData(false, true, true)]
    [InlineData(true, true, true)]
    public async Task AnAwaitedManifestKeepsItsPhysicalCardFromStagingThroughCommit(bool priest, bool direct, bool precommit)
    {
        using var game = new TestGame();
        var zones = game.Services.Zones;
        var forest = game.Place(game.Alice, "Forest", ZoneType.Library);
        var island = game.Place(game.Alice, "Island", ZoneType.Library);
        var side = game.Place(game.Bob, "Mountain", ZoneType.Hand);
        var land = (Permanent)game.Place(game.Bob, "Plains");
        if (priest) game.Place(game.Bob, "Containment Priest");
        var refBefore = forest.Ref;
        var moves = game.Record<CardMovedEvent>();
        var batch = game.Record<CardsMovedTogetherEvent>();
        Permanent? wrapper = null;
        var attempted = false;
        void Compete()
        {
            attempted = true;
            if (direct) Fx.MoveToExile(forest);
            else Fx.Mill(game.Alice, 1);
        }

        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => ReferenceEquals(move.Card, side),
            (move, _) =>
            {
                wrapper = ManifestEffect.Resolve(game.Alice, zones);
                if (!precommit) Compete();
                return move;
            }));
        if (precommit)
            game.Services.EventBus.Subscribe<Majik.Core.Domain.DomainEvents.PermanentTappedEvent>(e =>
            {
                Compete();
                // This other move belongs to the tap handler's event.
                zones.MoveCardTo(island, ZoneType.Graveyard);
            });

        await zones.MoveCardsToAsync([new ZoneMove(side, ZoneType.Graveyard)],
            new Majik.Core.Abilities.ResolutionContext(game.Alice, null, game.Context(game.Alice), []),
            prepared: precommit ? () => Fx.Tap(land, game.Bob) : null);

        Assert.True(attempted);
        var physical = moves.Where(m => ReferenceEquals(m.Card, forest) || ReferenceEquals(m.Card, wrapper)).ToArray();
        var departure = Assert.Single(physical);
        Assert.Equal(ZoneType.Library, departure.FromZone);
        Assert.Equal(priest ? ZoneType.Exile : ZoneType.Battlefield, departure.ToZone);
        Assert.Same(priest ? forest : wrapper, departure.Card);
        Assert.Equal(refBefore.Incarnation + 1, forest.Ref.Incarnation);
        Assert.DoesNotContain(forest, game.Alice.Zones.Graveyard.GetCards());
        Assert.Equal(priest ? 1 : 0, game.Alice.Zones.Exile.GetCards().Count());
        Assert.Equal(priest ? 0 : 1, game.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Count(p => p.IsFaceDown));
        var awaited = Assert.Single(batch);
        Assert.Equal(new ICard[] { side, departure.Card }, awaited.Moves.Moves.Select(m => m.Card));
        if (precommit)
        {
            var independent = Assert.Single(moves, m => ReferenceEquals(m.Card, island));
            Assert.Null(independent.Simultaneous);
            Assert.Equal(ZoneType.Graveyard, island.Zone);
        }
        else Assert.Equal(ZoneType.Library, island.Zone);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AReservedSingleManifestCommitsAfterItsPreparedCallback(bool priest)
    {
        using var game = new TestGame();
        var zones = game.Services.Zones;
        var forest = game.Place(game.Alice, "Forest", ZoneType.Library);
        var side = game.Place(game.Bob, "Mountain", ZoneType.Hand);
        var land = (Permanent)game.Place(game.Bob, "Plains");
        if (priest) game.Place(game.Bob, "Containment Priest");
        var moves = game.Record<CardMovedEvent>();
        Permanent? wrapper = null;
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => ReferenceEquals(move.Card, side),
            (move, _) => { wrapper = ManifestEffect.Resolve(game.Alice, zones); return null; }));
        game.Services.EventBus.Subscribe<Majik.Core.Domain.DomainEvents.PermanentTappedEvent>(
            _ => Fx.Mill(game.Alice, 1));

        await zones.MoveCardsToAsync([new ZoneMove(side, ZoneType.Graveyard)],
            new Majik.Core.Abilities.ResolutionContext(game.Alice, null, game.Context(game.Alice), []),
            prepared: () => Fx.Tap(land, game.Bob));

        var move = Assert.Single(moves);
        Assert.Equal(ZoneType.Library, move.FromZone);
        Assert.Equal(priest ? ZoneType.Exile : ZoneType.Battlefield, move.ToZone);
        Assert.Same(priest ? forest : wrapper, move.Card);
        Assert.Equal(ZoneType.Hand, side.Zone);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnEarlierUndispatchedMoveWinsOverAnAwaitedManifest(bool priest)
    {
        using var game = new TestGame();
        var zones = game.Services.Zones;
        game.SetTurn(game.Bob);
        var forest = game.Place(game.Alice, "Forest", ZoneType.Library);
        var side = game.Place(game.Bob, "Mountain", ZoneType.Hand);
        if (priest) game.Place(game.Bob, "Containment Priest");
        var offeredManifest = 0;
        Permanent? wrapper = null;
        var moves = game.Record<CardMovedEvent>();
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => ReferenceEquals(move.Card, side),
            (move, _) =>
            {
                Assert.Empty(moves);
                wrapper = ManifestEffect.Resolve(game.Alice, zones);
                Fx.MoveToExile(forest);
                return move;
            }));
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => move.Card is ManifestedCreature,
            (move, _) => { offeredManifest++; return move; }));

        await zones.MoveCardsToAsync([new ZoneMove(forest, ZoneType.Graveyard), new ZoneMove(side, ZoneType.Exile)],
            new Majik.Core.Abilities.ResolutionContext(game.Bob, null, game.Context(game.Bob), []));

        Assert.NotNull(wrapper);
        Assert.Equal(0, offeredManifest);
        Assert.Equal(new ICard[] { forest, side }, moves.Select(move => move.Card));
        Assert.Equal(ZoneType.Graveyard, forest.Zone);
        Assert.DoesNotContain(forest, game.Alice.Zones.Exile.GetCards());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACompletedReplacementRestagesItsManifestAfterAnEntryRetry(bool priest)
    {
        using var game = new TestGame();
        var zones = game.Services.Zones;
        var forest = game.Place(game.Alice, "Forest", ZoneType.Library);
        var side = game.Place(game.Alice, "Mountain", ZoneType.Hand);
        var retry = game.Place(game.Alice, "Island", ZoneType.Hand);
        if (priest) game.Place(game.Bob, "Containment Priest");
        var attempts = 0;
        var contributed = 0;
        Permanent? wrapper = null;
        var moves = game.Record<CardMovedEvent>();
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => ReferenceEquals(move.Card, side),
            (move, _) => { contributed++; wrapper = ManifestEffect.Resolve(game.Alice, zones); return move; }, oneShot: true));
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => ReferenceEquals(move.Card, retry),
            (move, _) =>
            {
                Fx.MoveToExile(forest);
                if (++attempts == 1) throw new EntryBoardChanged();
                return move;
            }));

        await zones.MoveCardsToAsync([new ZoneMove(side, ZoneType.Graveyard), new ZoneMove(retry, ZoneType.Graveyard)],
            new Majik.Core.Abilities.ResolutionContext(game.Alice, null, game.Context(game.Alice), []));

        Assert.Equal(2, attempts);
        Assert.Equal(1, contributed);
        var departure = Assert.Single(moves, m => m.FromZone == ZoneType.Library);
        Assert.Equal(priest ? ZoneType.Exile : ZoneType.Battlefield, departure.ToZone);
        Assert.Same(priest ? forest : wrapper, departure.Card);
    }

    [Fact]
    public async Task CancellingAwaitedManifestPreparationReleasesTheOriginalCard()
    {
        using var game = new TestGame();
        using var cancel = new CancellationTokenSource();
        var zones = game.Services.Zones;
        var forest = game.Place(game.Alice, "Forest", ZoneType.Library);
        var side = game.Place(game.Alice, "Mountain", ZoneType.Hand);
        var moves = game.Record<CardMovedEvent>();
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => ReferenceEquals(move.Card, side),
            (move, _) => { ManifestEffect.Resolve(game.Alice, zones); cancel.Cancel(); return move; }));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
            await zones.MoveCardsToAsync([new ZoneMove(side, ZoneType.Graveyard)],
                new Majik.Core.Abilities.ResolutionContext(game.Alice, null, game.Context(game.Alice), [], cancel.Token)));

        Assert.Empty(moves);
        Assert.Equal(ZoneType.Library, forest.Zone);
        Assert.Equal(ZoneType.Hand, side.Zone);
        Fx.MoveToExile(forest);
        Assert.Same(forest, Assert.Single(moves).Card);
        Assert.Equal(ZoneType.Exile, forest.Zone);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AManifestAnnouncementCanMoveTheCardAgain(bool priest)
    {
        using var game = new TestGame();
        var zones = game.Services.Zones;
        var forest = game.Place(game.Alice, "Forest", ZoneType.Library);
        var side = game.Place(game.Alice, "Mountain", ZoneType.Hand);
        if (priest) game.Place(game.Bob, "Containment Priest");
        var moves = game.Record<CardMovedEvent>();
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => ReferenceEquals(move.Card, side),
            (move, _) => { ManifestEffect.Resolve(game.Alice, zones); return null; }));
        game.Services.EventBus.Subscribe<CardMovedEvent>(move =>
        {
            if (move.FromZone == ZoneType.Library) zones.MoveCardTo(move.Card, ZoneType.Graveyard);
        });

        await zones.MoveCardsToAsync([new ZoneMove(side, ZoneType.Graveyard)],
            new Majik.Core.Abilities.ResolutionContext(game.Alice, null, game.Context(game.Alice), []));

        Assert.Equal(2, moves.Count);
        var departure = Assert.Single(moves, move => move.FromZone == ZoneType.Library);
        Assert.Equal(priest ? ZoneType.Exile : ZoneType.Battlefield, departure.ToZone);
        Assert.Equal(ZoneType.Graveyard, forest.Zone);
        Assert.Contains(forest, game.Alice.Zones.Graveyard.GetCards());
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task APreparedDrawCannotTakeTheReservedManifestSource(bool priest, bool keepSideMove)
    {
        using var game = new TestGame();
        var zones = game.Services.Zones;
        var forest = game.Place(game.Alice, "Forest", ZoneType.Library);
        var island = game.Place(game.Alice, "Island", ZoneType.Library);
        var side = game.Place(game.Bob, "Mountain", ZoneType.Hand);
        var plains = (Permanent)game.Place(game.Bob, "Plains");
        if (priest) game.Place(game.Bob, "Containment Priest");
        var original = forest.Ref;
        var moves = game.Record<CardMovedEvent>();
        var draws = game.Record<CardDrawnEvent>();
        Permanent? wrapper = null;
        var attempted = false;
        var observations = new List<bool>();
        game.Game.ObserveCard = (card, from) =>
        {
            if (from == ZoneType.Library && (ReferenceEquals(card, forest) || ReferenceEquals(card, wrapper)))
                observations.Add(attempted);
            return null;
        };
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => ReferenceEquals(move.Card, side),
            (move, _) =>
            {
                wrapper = ManifestEffect.Resolve(game.Alice, zones);
                return keepSideMove ? move : null;
            }));
        game.Services.EventBus.Subscribe<Majik.Core.Domain.DomainEvents.PermanentTappedEvent>(_ =>
        {
            attempted = true;
            Assert.Empty(Fx.DrawCardsForTests(game.Alice, 3));
        });

        await zones.MoveCardsToAsync([new ZoneMove(side, ZoneType.Graveyard)],
            new Majik.Core.Abilities.ResolutionContext(game.Alice, null, game.Context(game.Alice), []),
            prepared: () => Fx.Tap(plains, game.Bob));

        Assert.True(attempted);
        Assert.True(Assert.Single(observations));
        Assert.Empty(draws);
        Assert.Equal(0, game.Alice.CardsDrawnThisTurn);
        Assert.False(game.Alice.TriedToDrawFromEmptyLibrary);
        Assert.Empty(game.Alice.Zones.Hand.GetCards());
        Assert.Same(island, Assert.Single(game.Alice.Zones.Library.GetCards()));
        Assert.Equal(original.Incarnation + 1, forest.Ref.Incarnation);
        var departure = Assert.Single(moves, move => ReferenceEquals(move.Card, forest) || ReferenceEquals(move.Card, wrapper));
        Assert.Same(priest ? forest : wrapper, departure.Card);
        Assert.Equal(priest ? ZoneType.Exile : ZoneType.Battlefield, departure.ToZone);
        Assert.Equal(keepSideMove ? ZoneType.Graveyard : ZoneType.Hand, side.Zone);
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, false, false)]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    [InlineData(true, true, true)]
    public async Task TheManifestSourcesZoneNotificationSeesItsFinalPlacement(bool awaited, bool priest, bool keepSideMove)
    {
        using var game = new TestGame();
        var zones = game.Services.Zones;
        var forest = game.Place(game.Alice, "Forest", ZoneType.Library);
        var island = game.Place(game.Alice, "Island", ZoneType.Library);
        var side = game.Place(game.Bob, "Mountain", ZoneType.Hand);
        if (priest) game.Place(game.Bob, "Containment Priest");
        var original = forest.Ref;
        var moves = game.Record<CardMovedEvent>();
        var draws = game.Record<CardDrawnEvent>();
        var notifications = new List<(bool InSource, bool InExile)>();
        Permanent? wrapper = null;
        forest.ZoneChanged += (from, to) =>
        {
            if (from != ZoneType.Library || to != ZoneType.Exile) return;
            notifications.Add((game.Alice.Zones.Library.ContainsCard(forest), game.Alice.Zones.Exile.ContainsCard(forest)));
            Fx.DrawCardsForTests(game.Alice, 1);
            game.Alice.Zones.Hand.AddCard(forest);
            zones.MoveCardTo(forest, ZoneType.Graveyard);
        };

        if (awaited)
        {
            game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
                (move, _) => ReferenceEquals(move.Card, side),
                (move, _) =>
                {
                    wrapper = ManifestEffect.Resolve(game.Alice, zones);
                    return keepSideMove ? move : null;
                }));
            await zones.MoveCardsToAsync([new ZoneMove(side, ZoneType.Graveyard)],
                new Majik.Core.Abilities.ResolutionContext(game.Bob, null, game.Context(game.Bob), []));
        }
        else wrapper = ManifestEffect.Resolve(game.Alice, zones);

        Assert.Same(island, Assert.Single(draws).Card);
        Assert.Same(island, Assert.Single(game.Alice.Zones.Hand.CardsView));
        Assert.Empty(game.Alice.Zones.Library.CardsView);
        Assert.Equal((false, priest), Assert.Single(notifications));
        Assert.Equal(1, game.Alice.CardsDrawnThisTurn);
        Assert.Equal(original.Incarnation + 1, forest.Ref.Incarnation);
        var moved = Assert.Single(moves, move => ReferenceEquals(move.Card, forest) || ReferenceEquals(move.Card, wrapper));
        Assert.Same(priest ? forest : wrapper, moved.Card);
        Assert.Equal(priest ? ZoneType.Exile : ZoneType.Battlefield, moved.ToZone);
        if (priest) Assert.Same(forest, Assert.Single(game.Alice.Zones.Exile.CardsView));
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, false, true)]
    [InlineData(false, true, false)]
    [InlineData(false, true, true)]
    [InlineData(true, false, false)]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    [InlineData(true, true, true)]
    public async Task InstructionOrderChoosesAndProtectsTheAcceptedManifestCompetitor(bool bobActive, bool priest, bool sideFirst)
    {
        using var game = new TestGame();
        var zones = game.Services.Zones;
        game.SetTurn(bobActive ? game.Bob : game.Alice);
        var forest = game.Place(game.Alice, "Forest", ZoneType.Library);
        var island = game.Place(game.Alice, "Island", ZoneType.Library);
        var side = game.Place(game.Bob, "Mountain", ZoneType.Hand);
        if (priest) game.Place(game.Bob, "Containment Priest");
        var original = forest.Ref;
        var moves = game.Record<CardMovedEvent>();
        var draws = game.Record<CardDrawnEvent>();
        Permanent? wrapper = null;
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => ReferenceEquals(move.Card, side),
            (move, _) => { wrapper = ManifestEffect.Resolve(game.Alice, zones); return move; }));
        var forestMove = new ZoneMove(forest, ZoneType.Graveyard);
        var sideMove = new ZoneMove(side, ZoneType.Exile);
        var attempted = false;
        var batch = game.Record<CardsMovedTogetherEvent>();
        side.ZoneChanged += (from, to) =>
        {
            if (sideFirst && from == ZoneType.Hand && to == ZoneType.Exile)
                Fx.DrawCardsForTests(game.Alice, 1);
        };

        await zones.MoveCardsToAsync(sideFirst ? [sideMove, forestMove] : [forestMove, sideMove],
            new Majik.Core.Abilities.ResolutionContext(game.Bob, null, game.Context(game.Bob), []),
            prepared: sideFirst ? null : () =>
            {
                attempted = true;
                game.Alice.Zones.Battlefield.AddCard(forest);
                game.Alice.Zones.Battlefield.InsertCardAt(0, forest);
                Assert.Equal(ZoneType.Library, forest.Zone);
                Fx.DrawCardsForTests(game.Alice, 1);
            });

        Assert.Equal(!sideFirst, attempted);
        Assert.Equal(sideFirst ? 1 : 0, game.Alice.CardsDrawnThisTurn);
        if (sideFirst)
        {
            Assert.Same(island, Assert.Single(draws).Card);
            Assert.Same(island, Assert.Single(game.Alice.Zones.Hand.CardsView));
            Assert.Empty(game.Alice.Zones.Library.CardsView);
        }
        else
        {
            Assert.Empty(draws);
            Assert.Empty(game.Alice.Zones.Hand.CardsView);
            Assert.Same(island, Assert.Single(game.Alice.Zones.Library.CardsView));
        }
        Assert.Equal(original.Incarnation + 1, forest.Ref.Incarnation);
        var moved = Assert.Single(moves, move => ReferenceEquals(move.Card, forest) || ReferenceEquals(move.Card, wrapper));
        Assert.Same(sideFirst && !priest ? wrapper : forest, moved.Card);
        Assert.Equal(sideFirst ? priest ? ZoneType.Exile : ZoneType.Battlefield : ZoneType.Graveyard, moved.ToZone);
        Assert.Equal(ZoneType.Exile, side.Zone);
        var sideMoved = Assert.Single(moves, move => ReferenceEquals(move.Card, side));
        var expected = sideFirst ? new[] { sideMoved, moved } : [moved, sideMoved];
        Assert.Equal(expected, moves.Where(move => move.Simultaneous is not null));
        Assert.Equal(expected, Assert.Single(batch).Moves.Moves);
    }

    public static IEnumerable<object[]> CompetingContributionCases() =>
        from active in Enumerable.Range(0, 3)
        from priest in new[] { false, true }
        from synchronous in new[] { false, true }
        from rejection in Enumerable.Range(0, 3)
        select new object[] { active, priest, synchronous, rejection };

    [Theory]
    [MemberData(nameof(CompetingContributionCases))]
    public async Task AnEarlierOrdinaryContributionGetsPrecedenceAndPreservesAManifestFallback(
        int active, bool priest, bool synchronous, int rejection)
    {
        using var game = new TestGame(carol: new());
        var zones = game.Services.Zones;
        game.SetTurn(game.Players[active]);
        var forest = game.Place(game.Alice, "Forest", ZoneType.Library);
        var swamp = game.Place(game.Alice, "Swamp", ZoneType.Hand);
        var side = game.Place(game.Bob, "Mountain", ZoneType.Hand);
        if (priest) game.Place(game.Carol, "Containment Priest");
        var original = forest.Ref;
        var moves = game.Record<CardMovedEvent>();
        var batches = game.Record<CardsMovedTogetherEvent>();
        var offers = 0;
        Permanent? wrapper = null;
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => ReferenceEquals(move.Card, side),
            (move, _) => { wrapper = ManifestEffect.Resolve(game.Alice, zones); return move; }));
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => ReferenceEquals(move.Card, swamp), (move, _) => move,
            async (move, _, ctx) =>
            {
                if (synchronous) zones.MoveCardTo(forest, ZoneType.Graveyard);
                else await zones.MoveCardToAsync(forest, ZoneType.Graveyard, ctx);
                return move;
            }));
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => ReferenceEquals(move.Card, forest) && move.ToZone == ZoneType.Graveyard,
            (move, _) =>
            {
                offers++;
                return rejection switch { 1 => null, 2 => move with { ToZone = ZoneType.Library }, _ => move };
            }));

        await zones.MoveCardsToAsync([new ZoneMove(swamp, ZoneType.Graveyard), new ZoneMove(side, ZoneType.Exile)],
            new Majik.Core.Abilities.ResolutionContext(game.Bob, null, game.Context(game.Bob), []));

        Assert.Equal(1, offers);
        Assert.Equal(original.Incarnation + 1, forest.Ref.Incarnation);
        var departed = Assert.Single(moves, move => move.FromZone == ZoneType.Library);
        Assert.Same(rejection == 0 || priest ? forest : wrapper, departed.Card);
        Assert.Equal(rejection == 0 ? ZoneType.Graveyard : priest ? ZoneType.Exile : ZoneType.Battlefield, departed.ToZone);
        ICard[] order = rejection == 0 ? [swamp, forest, side] : [swamp, side, departed.Card];
        Assert.Equal(order, moves.Select(move => move.Card));
        Assert.Equal(moves, Assert.Single(batches).Moves.Moves);
    }

    [Theory]
    [InlineData(0, false, 0, false)]
    [InlineData(1, false, 0, false)]
    [InlineData(1, true, 0, false)]
    [InlineData(2, true, 0, false)]
    [InlineData(0, true, 1, false)]
    [InlineData(1, false, 1, false)]
    [InlineData(1, true, 2, false)]
    [InlineData(1, false, 0, true)]
    [InlineData(1, true, 1, true)]
    public async Task TheEligiblePhysicalMoveOwnsTheOneShotReplacement(
        int active, bool synchronous, int rejection, bool cancelProducer)
    {
        using var game = new TestGame(carol: new());
        var zones = game.Services.Zones;
        game.SetTurn(game.Players[active]);
        var forest = game.Place(game.Alice, "Forest", ZoneType.Library);
        var earlier = game.Place(game.Alice, "Swamp", ZoneType.Hand);
        var later = game.Place(game.Bob, "Mountain", ZoneType.Hand);
        var followUp = game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);
        var life = game.Alice.LifeTotal;
        var original = forest.Ref;
        var moves = game.Record<CardMovedEvent>();
        var applied = new List<ICard>();
        Permanent? wrapper = null;
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => ReferenceEquals(move.Card, later),
            (move, _) => { wrapper = ManifestEffect.Resolve(game.Alice, zones); return move; }));
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => ReferenceEquals(move.Card, earlier), (move, _) => move,
            async (move, _, ctx) =>
            {
                if (synchronous) zones.MoveCardTo(forest, ZoneType.Graveyard);
                else await zones.MoveCardToAsync(forest, ZoneType.Graveyard, ctx);
                return cancelProducer ? null : move;
            })
        {
            ExistingMoveContributionClaim = (move, card) =>
                ReferenceEquals(move.Card, earlier) && ReferenceEquals(card, forest),
        });
        if (rejection != 0)
            game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
                (move, _) => ReferenceEquals(move.Card, forest) && move.ToZone == ZoneType.Graveyard,
                (move, _) => rejection == 1 ? null : move with { ToZone = ZoneType.Library }));
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => move.ToZone == ZoneType.Battlefield
                && (move.Card is ManifestedCreature || ReferenceEquals(move.Card, followUp)),
            (move, _) => move with { ToZone = ZoneType.Exile },
            (move, _, _) =>
            {
                applied.Add(move.Card);
                Fx.GainLife(game.Alice, 1);
                return ValueTask.FromResult<ZoneMoveIntent?>(move with { ToZone = ZoneType.Exile });
            }, oneShot: true));

        var context = new Majik.Core.Abilities.ResolutionContext(game.Alice, null, game.Context(game.Alice), []);
        await zones.MoveCardsToAsync([new ZoneMove(earlier, ZoneType.Graveyard), new ZoneMove(later, ZoneType.Exile)], context);

        Assert.Equal(original.Incarnation + 1, forest.Ref.Incarnation);
        var forestMoved = Assert.Single(moves, move => move.FromZone == ZoneType.Library);
        Assert.Same(forest, forestMoved.Card);
        Assert.Equal(rejection == 0 ? ZoneType.Graveyard : ZoneType.Exile, forestMoved.ToZone);
        Assert.Equal(cancelProducer ? ZoneType.Hand : ZoneType.Graveyard, earlier.Zone);
        Assert.Equal(life + (rejection == 0 ? 0 : 1), game.Alice.LifeTotal);
        if (rejection == 0) Assert.Empty(applied);
        else Assert.Same(wrapper, Assert.Single(applied));

        await zones.MoveCardToAsync(followUp, ZoneType.Battlefield, context, game.Alice);

        Assert.Equal(life + 1, game.Alice.LifeTotal);
        Assert.Same(rejection == 0 ? followUp : wrapper, Assert.Single(applied));
        Assert.Equal(rejection == 0 ? ZoneType.Exile : ZoneType.Battlefield, followUp.Zone);
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(1, true)]
    [InlineData(2, true)]
    [InlineData(0, false)]
    [InlineData(1, false)]
    [InlineData(2, false)]
    public async Task ParentZoneNotificationDrawsAfterItsDeclaredContributionIsPlaced(int active, bool faceDown)
    {
        using var game = new TestGame(carol: new());
        game.SetTurn(game.Players[active]);
        var zones = game.Services.Zones;
        var forest = game.Place(game.Alice, "Forest", ZoneType.Library);
        var island = game.Place(game.Alice, "Island", ZoneType.Library);
        var mountain = game.Place(game.Bob, "Mountain", ZoneType.Hand);
        var original = forest.Ref;
        var destination = faceDown ? ZoneType.Exile : ZoneType.Graveyard;
        var moves = game.Record<CardMovedEvent>();
        var draws = game.Record<CardDrawnEvent>();
        var placementsAtNotification = new List<(bool ParentPlaced, bool ChildPlaced)>();
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => ReferenceEquals(move.Card, mountain),
            (move, _) =>
            {
                if (faceDown) zones.ExileFaceDown(forest, ZoneType.Library, [game.Carol]);
                else zones.MoveCardTo(forest, destination);
                return move;
            })
        {
            ExistingMoveContributionClaim = (_, card) => ReferenceEquals(card, forest),
        });
        mountain.ZoneChanged += (from, to) =>
        {
            if (from != ZoneType.Hand || to != ZoneType.Exile) return;
            placementsAtNotification.Add((game.Bob.Zones.Exile.ContainsCard(mountain),
                game.Alice.Zones.GetZone(destination).ContainsCard(forest)));
            Fx.DrawCardsForTests(game.Alice, 1);
        };

        await zones.MoveCardsToAsync([new ZoneMove(mountain, ZoneType.Exile)],
            Majik.Core.Abilities.ResolutionContext.For(game.Bob, null, game.Context(), null));

        Assert.Same(island, Assert.Single(draws).Card);
        Assert.Same(island, Assert.Single(game.Alice.Zones.Hand.CardsView));
        Assert.Empty(game.Alice.Zones.Library.CardsView);
        Assert.Same(forest, Assert.Single(game.Alice.Zones.GetZone(destination).CardsView));
        Assert.Equal(destination, forest.Zone);
        Assert.Equal(faceDown, forest.IsExiledFaceDown);
        Assert.Equal(faceDown ? [game.Carol] : [], forest.FaceDownExileLookers);
        Assert.Equal(1, game.Alice.CardsDrawnThisTurn);
        Assert.Equal(original.Incarnation + 1, forest.Ref.Incarnation);
        Assert.Equal((true, true), Assert.Single(placementsAtNotification));
        var departure = Assert.Single(moves, move => ReferenceEquals(move.Card, forest));
        Assert.Equal(ZoneType.Library, departure.FromZone);
        Assert.Equal(destination, departure.ToZone);
        Assert.Equal(original, departure.DepartingObject);
    }

    [Theory]
    [InlineData(0, false, ZoneType.Exile, false)]
    [InlineData(1, false, ZoneType.Exile, false)]
    [InlineData(2, false, ZoneType.Exile, false)]
    [InlineData(0, true, ZoneType.Exile, false)]
    [InlineData(1, true, ZoneType.Exile, false)]
    [InlineData(2, true, ZoneType.Exile, false)]
    [InlineData(0, false, ZoneType.Graveyard, false)]
    [InlineData(1, false, ZoneType.Graveyard, false)]
    [InlineData(2, false, ZoneType.Graveyard, false)]
    [InlineData(0, true, ZoneType.Exile, true)]
    [InlineData(1, true, ZoneType.Exile, true)]
    [InlineData(2, true, ZoneType.Exile, true)]
    [InlineData(0, false, ZoneType.Battlefield, false)]
    [InlineData(1, false, ZoneType.Battlefield, false)]
    [InlineData(2, false, ZoneType.Battlefield, false)]
    [InlineData(0, true, ZoneType.Battlefield, false)]
    [InlineData(1, true, ZoneType.Battlefield, false)]
    [InlineData(2, true, ZoneType.Battlefield, false)]
    public async Task DeclaredMoveArbitratesWithALaterDirectBattlefieldAdd(
        int active, bool removeFirst, ZoneType winner, bool redirectToHand)
    {
        using var game = new TestGame(carol: new());
        game.SetTurn(game.Players[active]);
        var zones = game.Services.Zones;
        var forest = game.Place(game.Alice, "Forest", ZoneType.Library);
        var island = game.Place(game.Alice, "Island", ZoneType.Library);
        var mountain = game.Place(game.Bob, "Mountain", ZoneType.Hand);
        var original = forest.Ref;
        var moves = game.Record<CardMovedEvent>();
        var oneShotUses = new List<ICard>();
        var battlefieldChoices = new List<ICard>();
        var skippedChoices = new List<ICard>();
        var battlefield = game.Alice.Zones.Battlefield;
        var plains = game.Place(game.Alice, "Plains", ZoneType.Battlefield);
        var insertFirst = removeFirst && winner == ZoneType.Battlefield;
        zones.ChoiceReplacementSkipped += (card, _) => skippedChoices.Add(card);
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => move.FromZone == ZoneType.Library && move.ToZone == ZoneType.Exile && redirectToHand,
            (move, _) => { oneShotUses.Add(move.Card); return move with { ToZone = ZoneType.Hand }; }, oneShot: true));
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => ReferenceEquals(move.Card, forest) && move.ToZone == ZoneType.Battlefield,
            (move, _) => { battlefieldChoices.Add(move.Card); return move; },
            (move, _, _) => { battlefieldChoices.Add(move.Card); return ValueTask.FromResult<ZoneMoveIntent?>(move); }));
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => ReferenceEquals(move.Card, forest) && move.ToZone == ZoneType.Exile && winner == ZoneType.Battlefield,
            (_, _) => null));
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => ReferenceEquals(move.Card, mountain),
            (move, _) =>
            {
                if (winner == ZoneType.Graveyard) zones.MoveCardTo(forest, ZoneType.Graveyard);
                else zones.ExileFaceDown(forest, ZoneType.Library, [game.Carol]);
                if (removeFirst) Assert.True(game.Alice.Zones.Library.RemoveCard(forest));
                if (insertFirst) battlefield.InsertCardAt(0, forest);
                else battlefield.AddCard(forest);
                return move;
            })
        {
            ExistingMoveContributionClaim = (_, card) => ReferenceEquals(card, forest),
        });

        await zones.MoveCardsToAsync([new ZoneMove(mountain, ZoneType.Exile)],
            Majik.Core.Abilities.ResolutionContext.For(game.Bob, null, game.Context(), null));
        if (redirectToHand) zones.ExileFaceDown(island, ZoneType.Library, [game.Bob]);

        var destination = redirectToHand ? ZoneType.Hand : winner;
        Assert.Equal(destination, forest.Zone);
        Assert.Contains(forest, game.Alice.Zones.GetZone(destination).CardsView);
        Assert.Equal(destination == ZoneType.Exile, forest.IsExiledFaceDown);
        Assert.Equal(destination == ZoneType.Exile ? [game.Carol] : [], forest.FaceDownExileLookers);
        Assert.Equal(original.Incarnation + 1, forest.Ref.Incarnation);
        Assert.DoesNotContain(forest, game.Alice.Zones.Library.CardsView);
        var departure = Assert.Single(moves, move => ReferenceEquals(move.Card, forest));
        Assert.Equal(ZoneType.Library, departure.FromZone);
        Assert.Equal(destination, departure.ToZone);
        Assert.Equal(original, departure.DepartingObject);
        Assert.Empty(battlefieldChoices);
        Assert.Equal(winner == ZoneType.Battlefield ? [forest] : [], skippedChoices);
        if (destination == ZoneType.Battlefield)
            Assert.Equal(insertFirst ? [forest, plains] : [plains, forest], battlefield.CardsView);
        if (redirectToHand)
        {
            Assert.Same(forest, Assert.Single(oneShotUses));
            Assert.Contains(island, game.Alice.Zones.Exile.CardsView);
            Assert.Equal([game.Bob], island.FaceDownExileLookers);
        }
    }

    [Theory]
    [InlineData(0, false, false)]
    [InlineData(1, false, false)]
    [InlineData(2, false, false)]
    [InlineData(0, true, false)]
    [InlineData(1, true, false)]
    [InlineData(2, true, false)]
    [InlineData(0, false, true)]
    [InlineData(1, false, true)]
    [InlineData(2, false, true)]
    public async Task AnEarlierDeclaredBattlefieldInsertPrecedesALaterManifest(int active, bool priest, bool cancelManifest)
    {
        using var game = new TestGame(carol: new());
        game.SetTurn(game.Players[active]);
        var zones = game.Services.Zones;
        var forest = game.Place(game.Alice, "Forest", ZoneType.Library);
        var island = game.Place(game.Alice, "Island", ZoneType.Library);
        var swamp = game.Place(game.Bob, "Swamp", ZoneType.Hand);
        var mountain = game.Place(game.Carol, "Mountain", ZoneType.Hand);
        var plains = game.Place(game.Alice, "Plains", ZoneType.Battlefield);
        if (priest) game.Place(game.Carol, "Containment Priest");
        var original = forest.Ref;
        var moves = game.Record<CardMovedEvent>();
        var together = game.Record<CardsMovedTogetherEvent>();
        var visits = new List<ICard>();
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => ReferenceEquals(move.Card, swamp),
            (move, _) =>
            {
                visits.Add(move.Card);
                game.Alice.Zones.Battlefield.InsertCardAt(0, forest);
                return move;
            })
        {
            ExistingMoveContributionClaim = (_, card) => ReferenceEquals(card, forest),
        });
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => ReferenceEquals(move.Card, mountain),
            (move, _) => { visits.Add(move.Card); ManifestEffect.Resolve(game.Alice, zones); return move; })
        {
            ExistingMoveContributionClaim = (_, card) => ReferenceEquals(card, forest),
        });
        if (cancelManifest)
            game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
                (move, _) => move.Card is ManifestedCreature && move.ToZone == ZoneType.Battlefield, (_, _) => null));

        await zones.MoveCardsToAsync([new ZoneMove(swamp, ZoneType.Exile), new ZoneMove(mountain, ZoneType.Exile)],
            Majik.Core.Abilities.ResolutionContext.For(game.Bob, null, game.Context(), null));

        Assert.Equal(active == 2 ? [mountain, swamp] : [swamp, mountain], visits);
        Assert.Equal(ZoneType.Battlefield, forest.Zone);
        Assert.Equal([forest, plains], game.Alice.Zones.Battlefield.CardsView);
        Assert.Same(island, Assert.Single(game.Alice.Zones.Library.CardsView));
        Assert.Empty(game.Alice.Zones.Exile.CardsView);
        Assert.Equal(original.Incarnation + 1, forest.Ref.Incarnation);
        Assert.Equal(new ICard[] { swamp, forest, mountain }, moves.Select(move => move.Card));
        var departure = Assert.Single(moves, move => move.FromZone == ZoneType.Library);
        Assert.Same(forest, departure.Card);
        Assert.Equal(original, departure.DepartingObject);
        Assert.Equal(moves, Assert.Single(together).Moves.Moves);
    }

    public static IEnumerable<object[]> DirectBattlefieldFallbackCases() =>
        from active in Enumerable.Range(0, 3)
        from earlierResult in Enumerable.Range(0, 3)
        from retries in new[] { 0, 2 }
        select new object[] { active, earlierResult, retries };

    [Theory]
    [MemberData(nameof(DirectBattlefieldFallbackCases))]
    public async Task ADeclaredDirectBattlefieldFallbackKeepsItsOneShotThroughRetries(int active, int earlierResult, int retries)
    {
        using var game = new TestGame(carol: new());
        game.SetTurn(game.Players[active]);
        var zones = game.Services.Zones;
        var forest = game.Place(game.Alice, "Forest", ZoneType.Library);
        var island = game.Place(game.Alice, "Island", ZoneType.Library);
        var swamp = game.Place(game.Bob, "Swamp", ZoneType.Hand);
        var mountain = game.Place(game.Carol, "Mountain", ZoneType.Hand);
        var plains = game.Place(game.Alice, "Plains", ZoneType.Battlefield);
        var original = forest.Ref;
        var moves = game.Record<CardMovedEvent>();
        var together = game.Record<CardsMovedTogetherEvent>();
        var visits = new List<ICard>();
        var oneShotUses = new List<ICard>();
        var attempts = 0;
        var exiledAtAnnouncement = false;
        game.Services.EventBus.Subscribe<CardMovedEvent>(move =>
        {
            if (ReferenceEquals(move.Card, forest)) exiledAtAnnouncement = forest.IsExiledFaceDown;
        });
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => ReferenceEquals(move.Card, swamp), (move, _) => move,
            (move, _, ctx) =>
            {
                visits.Add(move.Card);
                zones.ExileFaceDown(forest, ZoneType.Library, [game.Bob]);
                game.Alice.Zones.Battlefield.AddCard(forest);
                ctx.EntryBatch!.Defer(game.Alice, () =>
                {
                    Assert.Equal(original, forest.Ref);
                    Assert.Same(forest, game.Alice.Zones.Library.CardsView[0]);
                    Assert.Empty(moves);
                    if (attempts++ < retries) throw new EntryBoardChanged();
                });
                return ValueTask.FromResult<ZoneMoveIntent?>(move);
            })
        {
            ExistingMoveContributionClaim = (_, card) => ReferenceEquals(card, forest),
        });
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => ReferenceEquals(move.Card, mountain),
            (move, _) => { visits.Add(move.Card); ManifestEffect.Resolve(game.Alice, zones); return move; })
        {
            ExistingMoveContributionClaim = (_, card) => ReferenceEquals(card, forest),
        });
        if (earlierResult != 0)
            game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
                (move, _) => ReferenceEquals(move.Card, forest) && move.ToZone == ZoneType.Exile,
                (move, _) => earlierResult == 1 ? null : move with { ToZone = ZoneType.Library }));
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => move.ToZone == ZoneType.Battlefield
                && (ReferenceEquals(move.Card, forest) || ReferenceEquals(move.Card, island) || move.Card is ManifestedCreature),
            (move, _) => { oneShotUses.Add(move.Card); return move with { EntersTapped = true }; }, oneShot: true));

        await zones.MoveCardsToAsync([new ZoneMove(swamp, ZoneType.Exile), new ZoneMove(mountain, ZoneType.Exile)],
            Majik.Core.Abilities.ResolutionContext.For(game.Bob, null, game.Context(), null));

        Assert.Equal(retries + 1, attempts);
        Assert.Equal(active == 2 ? [mountain, swamp] : [swamp, mountain], visits);
        var exiled = earlierResult == 0;
        Assert.Equal(exiled ? ZoneType.Exile : ZoneType.Battlefield, forest.Zone);
        Assert.Equal(exiled, exiledAtAnnouncement);
        Assert.Equal(exiled ? [game.Bob] : [], forest.FaceDownExileLookers);
        Assert.Equal(exiled ? [plains] : [plains, forest], game.Alice.Zones.Battlefield.CardsView);
        Assert.Equal(exiled ? [forest] : [], game.Alice.Zones.Exile.CardsView);
        Assert.Same(island, Assert.Single(game.Alice.Zones.Library.CardsView));
        Assert.Equal(original.Incarnation + 1, forest.Ref.Incarnation);
        Assert.Equal(new ICard[] { swamp, forest, mountain }, moves.Select(move => move.Card));
        var departure = Assert.Single(moves, move => move.FromZone == ZoneType.Library);
        Assert.Same(forest, departure.Card);
        Assert.Equal(original, departure.DepartingObject);
        Assert.Equal(moves, Assert.Single(together).Moves.Moves);
        if (exiled) Assert.Empty(oneShotUses);
        else Assert.True(Assert.IsAssignableFrom<Permanent>(forest).IsTapped);

        zones.MoveCardTo(island, ZoneType.Battlefield);

        Assert.Same(exiled ? island : forest, Assert.Single(oneShotUses));
        Assert.Equal(exiled, Assert.IsAssignableFrom<Permanent>(island).IsTapped);
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, false)]
    [InlineData(2, false)]
    [InlineData(0, true)]
    [InlineData(1, true)]
    [InlineData(2, true)]
    public async Task FaceDownExileWaitsForTheEarlierPhysicalMoveBeforeSpendingAOneShot(int active, bool cancelEarlier)
    {
        using var game = new TestGame(carol: new());
        game.SetTurn(game.Players[active]);
        var zones = game.Services.Zones;
        var forest = game.Place(game.Alice, "Forest", ZoneType.Library);
        var island = game.Place(game.Alice, "Island", ZoneType.Library);
        var mountain = game.Place(game.Bob, "Mountain", ZoneType.Hand);
        var library = game.Alice.Zones.Library;
        var original = forest.Ref;
        var moves = game.Record<CardMovedEvent>();
        var oneShotUses = new List<ICard>();
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => move.FromZone == ZoneType.Library && move.ToZone == ZoneType.Exile,
            (move, _) => { oneShotUses.Add(move.Card); return move with { ToZone = ZoneType.Hand }; }, oneShot: true));
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => ReferenceEquals(move.Card, mountain),
            (move, _) =>
            {
                zones.MoveCardTo(forest, ZoneType.Graveyard);
                zones.ExileFaceDown(forest, ZoneType.Library, [game.Alice]);
                Assert.Equal(original, forest.Ref);
                Assert.Same(forest, library.GetCards().First());
                Assert.Empty(oneShotUses);
                return move;
            })
        {
            ExistingMoveContributionClaim = (move, card) => ReferenceEquals(move.Card, mountain) && ReferenceEquals(card, forest),
        });
        if (cancelEarlier)
            game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
                (move, _) => ReferenceEquals(move.Card, forest) && move.ToZone == ZoneType.Graveyard,
                (_, _) => null));

        await zones.MoveCardsToAsync([new ZoneMove(mountain, ZoneType.Exile)],
            Majik.Core.Abilities.ResolutionContext.For(game.Bob, null, game.Context(), null));

        Assert.Equal(new ICard[] { mountain, forest }, moves.Select(move => move.Card));
        Assert.Equal(original, moves[1].DepartingObject);
        Assert.Equal(ZoneType.Library, moves[1].FromZone);
        Assert.Equal(original.Incarnation + 1, forest.Ref.Incarnation);
        Assert.Same(island, Assert.Single(library.GetCards()));
        Assert.Equal(cancelEarlier ? ZoneType.Hand : ZoneType.Graveyard, forest.Zone);
        Assert.False(forest.IsExiledFaceDown);
        if (cancelEarlier) Assert.Same(forest, Assert.Single(oneShotUses));
        else Assert.Empty(oneShotUses);

        zones.ExileFaceDown(island, ZoneType.Library, [game.Alice]);

        Assert.Same(island, moves[2].Card);
        Assert.Same(cancelEarlier ? forest : island, Assert.Single(oneShotUses));
        Assert.Equal(cancelEarlier ? ZoneType.Exile : ZoneType.Hand, island.Zone);
        Assert.Equal(cancelEarlier, island.IsExiledFaceDown);
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, false)]
    [InlineData(2, false)]
    [InlineData(0, true)]
    [InlineData(1, true)]
    [InlineData(2, true)]
    public async Task NestedFaceDownExileKeepsItsLookersAndInstructionOrderOnRetry(int active, bool cancelEarlier)
    {
        using var game = new TestGame(carol: new());
        game.SetTurn(game.Players[active]);
        var zones = game.Services.Zones;
        var forest = game.Place(game.Alice, "Forest", ZoneType.Library);
        var island = game.Place(game.Alice, "Island", ZoneType.Library);
        var parent = game.Place(game.Alice, "Swamp", ZoneType.Hand);
        var earlier = game.Place(game.Bob, "Mountain", ZoneType.Hand);
        var later = game.Place(game.Carol, "Plains", ZoneType.Hand);
        var original = forest.Ref;
        var moves = game.Record<CardMovedEvent>();
        var batch = game.Record<CardsMovedTogetherEvent>();
        var oneShotUses = 0;
        var attempts = 0;
        var faceDownAtAnnouncement = false;
        game.Services.EventBus.Subscribe<CardMovedEvent>(move =>
        {
            if (ReferenceEquals(move.Card, forest)) faceDownAtAnnouncement = forest.IsExiledFaceDown;
        });
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => ReferenceEquals(move.Card, parent), (move, _) => move,
            async (move, _, ctx) =>
            {
                await zones.MoveCardsToAsync([new(earlier, ZoneType.Exile), new(later, ZoneType.Exile)], ctx);
                ctx.EntryBatch!.Defer(game.Alice, () =>
                {
                    Assert.Equal(original, forest.Ref);
                    Assert.Same(forest, game.Alice.Zones.Library.GetCards().First());
                    Assert.Empty(moves);
                    Assert.Equal(cancelEarlier ? 1 : 0, oneShotUses);
                    if (++attempts == 1) throw new EntryBoardChanged();
                });
                return move;
            })
        {
            ExistingMoveContributionClaim = (_, card) => ReferenceEquals(card, earlier) || ReferenceEquals(card, later)
                || ReferenceEquals(card, forest),
        });
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => ReferenceEquals(move.Card, earlier),
            (move, _) => { zones.MoveCardTo(forest, ZoneType.Graveyard); return move; })
        {
            ExistingMoveContributionClaim = (_, card) => ReferenceEquals(card, forest),
        });
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => ReferenceEquals(move.Card, later),
            (move, _) => { zones.ExileFaceDown(forest, ZoneType.Library, [game.Alice, game.Carol]); return move; })
        {
            ExistingMoveContributionClaim = (_, card) => ReferenceEquals(card, forest),
        });
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => cancelEarlier && ReferenceEquals(move.Card, forest) && move.ToZone == ZoneType.Graveyard,
            (_, _) => null));
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => ReferenceEquals(move.Card, forest) && move.ToZone == ZoneType.Exile,
            (move, _) => { oneShotUses++; return move; }, oneShot: true));

        await zones.MoveCardsToAsync([new ZoneMove(parent, ZoneType.Graveyard)],
            Majik.Core.Abilities.ResolutionContext.For(game.Bob, null, game.Context(), null));

        Assert.Equal(2, attempts);
        Assert.Equal(cancelEarlier ? 1 : 0, oneShotUses);
        Assert.Equal(cancelEarlier ? [parent, earlier, later, forest] : new ICard[] { parent, earlier, forest, later },
            moves.Select(move => move.Card));
        Assert.Equal(moves, Assert.Single(batch).Moves.Moves);
        var departure = Assert.Single(moves, move => move.FromZone == ZoneType.Library);
        Assert.Same(forest, departure.Card);
        Assert.Equal(original, departure.DepartingObject);
        Assert.Equal(original.Incarnation + 1, forest.Ref.Incarnation);
        Assert.Same(island, Assert.Single(game.Alice.Zones.Library.GetCards()));
        Assert.Equal(cancelEarlier ? ZoneType.Exile : ZoneType.Graveyard, forest.Zone);
        Assert.Equal(cancelEarlier, faceDownAtAnnouncement);
        if (cancelEarlier)
        {
            Assert.Same(forest, Assert.Single(game.Alice.Zones.Exile.GetCards()));
            Assert.Equal([game.Alice, game.Carol], forest.FaceDownExileLookers);
            Assert.False(forest.MayLookAtFaceDownExile(game.Bob));
        }
        else Assert.Empty(forest.FaceDownExileLookers);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task MoxDiamondAsksForADiscardOnlyWhenItsEntryCanWin(bool bobActive, bool rejectEarlier)
    {
        using var game = new TestGame();
        var zones = game.Services.Zones;
        game.SetTurn(bobActive ? game.Bob : game.Alice);
        var mox = game.Place(game.Alice, Majik.Core.CardData.Factories.MoxDiamondFactory.Create(
            game.Alice, game.Services.Replacements, agentSelector: null), ZoneType.Library);
        var land = game.Place(game.Alice, "Forest", ZoneType.Hand);
        var earlier = game.Place(game.Bob, "Mountain", ZoneType.Hand);
        var original = mox.Ref;
        var moves = game.Record<CardMovedEvent>();
        var discards = game.Record<DiscardedEvent>();
        Permanent? wrapper = null;
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => ReferenceEquals(move.Card, earlier),
            (move, _) => { wrapper = ManifestEffect.Resolve(game.Alice, zones); return move; })
        {
            ExistingMoveContributionClaim = (move, card) =>
                ReferenceEquals(move.Card, earlier) && ReferenceEquals(card, mox),
        });
        if (rejectEarlier)
        {
            game.Script(game.Alice).QueueYesNo(true);
            game.Script(game.Alice).QueueFromHand(land);
            game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
                (move, _) => move.Card is ManifestedCreature, (_, _) => null));
        }

        var context = new Majik.Core.Abilities.ResolutionContext(game.Alice, null, game.Context(game.Alice), []);
        await zones.MoveCardsToAsync([new ZoneMove(earlier, ZoneType.Exile), new ZoneMove(mox, ZoneType.Battlefield)], context);

        Assert.Equal(original.Incarnation + 1, mox.Ref.Incarnation);
        var entered = Assert.Single(moves, move => move.FromZone == ZoneType.Library);
        Assert.Same(rejectEarlier ? mox : wrapper, entered.Card);
        Assert.Equal(ZoneType.Battlefield, entered.ToZone);
        Assert.Equal(rejectEarlier ? ZoneType.Graveyard : ZoneType.Hand, land.Zone);
        if (rejectEarlier) Assert.Same(land, Assert.Single(discards).Card);
        else Assert.Empty(discards);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task MoxDiamondClaimsOnlyItsChoosersHandWithoutDelayingIndependentChoices(bool bobActive, bool crossController)
    {
        using var game = new TestGame(carol: new());
        var zones = game.Services.Zones;
        game.SetTurn(bobActive ? game.Bob : game.Alice);
        var owner = crossController ? game.Alice : game.Bob;
        var mox = game.Place(owner, Majik.Core.CardData.Factories.MoxDiamondFactory.Create(
            owner, game.Services.Replacements, agentSelector: null), ZoneType.Library);
        var land = game.Place(game.Bob, "Forest", ZoneType.Hand);
        var shockLand = (Permanent)game.Place(game.Alice, "Hallowed Fountain", ZoneType.Hand);
        var independent = game.Place(game.Alice, "Invasion of Gobakhan // Lightshield Array", ZoneType.Hand);
        var life = game.Alice.LifeTotal;
        var questions = new List<Decision>();
        game.Services.Decisions.Decided += entry => questions.Add(entry.Decision);
        game.Script(game.Alice).QueueYesNo(true);
        game.Script(game.Alice).QueueChoice(_ => [game.Carol]);
        game.Script(game.Bob).QueueYesNo(true);
        game.Script(game.Bob).QueueFromHand(land);
        var moves = game.Record<CardMovedEvent>();
        var discards = game.Record<DiscardedEvent>();
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => ReferenceEquals(move.Card, land) && move.ToZone == ZoneType.Battlefield, (move, _) => move,
            (_, _, _) => throw new InvalidOperationException("The losing land entry was prepared."), oneShot: true));

        var context = new Majik.Core.Abilities.ResolutionContext(game.Alice, null, game.Context(game.Alice), []);
        await zones.MoveCardsToAsync([
            new ZoneMove(mox, ZoneType.Battlefield, game.Bob),
            new ZoneMove(land, ZoneType.Battlefield, game.Alice),
            new ZoneMove(shockLand, ZoneType.Battlefield),
            new ZoneMove(independent, ZoneType.Battlefield)], context);

        (Majik.Core.Players.Player, DecisionReason)[] aliceQuestions = [(game.Alice, DecisionReason.AsEnters), (game.Alice, DecisionReason.Player)];
        (Majik.Core.Players.Player, DecisionReason)[] bobQuestions = [(game.Bob, DecisionReason.May), (game.Bob, DecisionReason.FromHand)];
        Assert.Equal(bobActive ? [.. bobQuestions, .. aliceQuestions] : aliceQuestions.Concat(bobQuestions),
            questions.Select(question => (question.For, question.Context.Reason)));
        Assert.Equal(shockLand.Name, Assert.Single(questions, question => question.Context.Reason == DecisionReason.AsEnters).Context.SourceName);
        Assert.Equal(ZoneType.Battlefield, mox.Zone);
        Assert.Same(game.Bob, mox.Controller);
        Assert.Equal(ZoneType.Graveyard, land.Zone);
        Assert.Equal(ZoneType.Battlefield, shockLand.Zone);
        Assert.False(shockLand.IsTapped);
        Assert.Equal(life - 2, game.Alice.LifeTotal);
        Assert.Same(land, Assert.Single(discards).Card);
        Assert.Equal(new ICard[] { mox, land, shockLand, independent }, moves.Select(move => move.Card));
    }

    [Theory]
    [InlineData(0, false, false)]
    [InlineData(1, true, false)]
    [InlineData(2, false, false)]
    [InlineData(2, true, false)]
    [InlineData(2, false, true)]
    [InlineData(2, true, true)]
    public async Task NestedContributionsFollowTheirParentBeforeALaterSibling(int active, bool rejectEarlier, bool retry)
    {
        using var game = new TestGame(carol: new());
        var zones = game.Services.Zones;
        game.SetTurn(game.Players[active]);
        var forest = game.Place(game.Alice, "Forest", ZoneType.Library);
        var parent = game.Place(game.Alice, "Swamp", ZoneType.Hand);
        var earlier = game.Place(game.Bob, "Mountain", ZoneType.Hand);
        var later = game.Place(game.Carol, "Plains", ZoneType.Hand);
        var tail = retry ? game.Place(game.Bob, "Wastes", ZoneType.Hand) : null;
        var moves = game.Record<CardMovedEvent>();
        var batch = game.Record<CardsMovedTogetherEvent>();
        var visits = new List<ICard>();
        var callbacks = new List<string>();
        var original = forest.Ref;
        var manifestOffers = 0;
        var attempts = 0;
        Permanent? wrapper = null;
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => ReferenceEquals(move.Card, parent), (move, _) => move,
            async (move, _, ctx) =>
            {
                List<ZoneMove> children = [new(earlier, ZoneType.Exile), new(later, ZoneType.Exile)];
                if (tail is not null) children.Add(new(tail, ZoneType.Exile));
                await zones.MoveCardsToAsync(children, ctx, prepared: () => callbacks.Add("children"));
                return move;
            })
        {
            ExistingMoveContributionClaim = (move, card) =>
                ReferenceEquals(move.Card, parent) && (ReferenceEquals(card, forest) || ReferenceEquals(card, earlier)
                    || ReferenceEquals(card, later) || ReferenceEquals(card, tail)),
        });
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => ReferenceEquals(move.Card, earlier), (move, _) => move,
            async (move, _, ctx) =>
            {
                visits.Add(move.Card);
                await zones.MoveCardsToAsync([new ZoneMove(forest, ZoneType.Graveyard)], ctx,
                    prepared: () => callbacks.Add("earlier"));
                return move;
            })
        {
            ExistingMoveContributionClaim = (move, card) =>
                ReferenceEquals(move.Card, earlier) && ReferenceEquals(card, forest),
        });
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => ReferenceEquals(move.Card, later), (move, _) => move,
            async (move, _, ctx) =>
            {
                visits.Add(move.Card);
                await zones.MoveCardsToAsync([], ctx, prepared: () => callbacks.Add("later"));
                wrapper = ManifestEffect.Resolve(game.Alice, zones);
                return move;
            }));
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => rejectEarlier && ReferenceEquals(move.Card, forest) && move.ToZone == ZoneType.Graveyard,
            (_, _) => null));
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => move.Card is ManifestedCreature,
            (move, _) => { manifestOffers++; return move; }, oneShot: true));
        if (tail is not null)
            game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
                (move, _) => ReferenceEquals(move.Card, tail),
                (move, _) => ++attempts == 1 ? throw new EntryBoardChanged() : move));

        await zones.MoveCardsToAsync([new ZoneMove(parent, ZoneType.Graveyard)],
            new Majik.Core.Abilities.ResolutionContext(game.Bob, null, game.Context(game.Bob), []),
            prepared: () => callbacks.Add("root"));

        Assert.Equal(active == 2 ? new[] { later, earlier } : [earlier, later], visits);
        Assert.Equal(new[] { "root", "children", "earlier", "later" }, callbacks);
        Assert.Equal(rejectEarlier ? 1 : 0, manifestOffers);
        Assert.Equal(retry ? 2 : 0, attempts);
        var departed = Assert.Single(moves, move => move.FromZone == ZoneType.Library);
        Assert.Same(rejectEarlier ? wrapper : forest, departed.Card);
        Assert.Equal(rejectEarlier ? ZoneType.Battlefield : ZoneType.Graveyard, departed.ToZone);
        Assert.Equal(original.Incarnation + 1, forest.Ref.Incarnation);
        List<ICard> expected = rejectEarlier ? [parent, earlier, later, departed.Card] : [parent, earlier, forest, later];
        if (tail is not null) expected.Add(tail);
        Assert.Equal(expected, moves.Select(move => move.Card));
        Assert.Equal(moves, Assert.Single(batch).Moves.Moves);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnUndeclaredExistingMoveFailsBeforeItJoinsTheBatch(bool synchronousProducer)
    {
        using var game = new TestGame();
        var zones = game.Services.Zones;
        var input = game.Place(game.Alice, "Swamp", ZoneType.Hand);
        var producer = game.Place(game.Alice, "Mountain", ZoneType.Hand);
        var land = game.Place(game.Alice, "Forest", ZoneType.Hand);
        var moves = game.Record<CardMovedEvent>();
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => ReferenceEquals(move.Card, input),
            (move, _) => { zones.MoveCardTo(producer, ZoneType.Exile); return move; }));
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => ReferenceEquals(move.Card, producer),
            (_, _) => { zones.ExileFaceDown(land, ZoneType.Hand, [game.Alice]); return null; },
            async (_, _, ctx) => { await zones.MoveCardToAsync(land, ZoneType.Graveyard, ctx); return null; })
        {
            ExistingMoveContributionClaim = (_, _) => false,
        });

        var context = Majik.Core.Abilities.ResolutionContext.For(game.Alice, null, game.Context(), null);
        var failure = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await zones.MoveCardToAsync(synchronousProducer ? input : producer, ZoneType.Graveyard, context));

        Assert.Contains("Mountain contributed an undeclared move of Forest", failure.Message);
        Assert.Empty(moves);
        Assert.Equal(ZoneType.Hand, land.Zone);
        Assert.False(land.IsExiledFaceDown);
        Assert.Equal(ZoneType.Hand, producer.Zone);
        await zones.MoveCardToAsync(land, ZoneType.Exile, context);
        Assert.Same(land, Assert.Single(moves).Card);
    }

    [Fact]
    public async Task ARetainedDeclarationChecksAnOpaqueDescendantAgainstThePhysicalCard()
    {
        using var game = new TestGame();
        var zones = game.Services.Zones;
        game.SetTurn(game.Bob);
        var forest = game.Place(game.Alice, "Forest", ZoneType.Library);
        var producer = game.Place(game.Bob, "Mountain", ZoneType.Hand);
        var child = game.Place(game.Alice, "Swamp", ZoneType.Hand);
        var retry = game.Place(game.Bob, "Island", ZoneType.Hand);
        var attempts = 0;
        var producerCalls = 0;
        var original = forest.Ref;
        var moves = game.Record<CardMovedEvent>();
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => ReferenceEquals(move.Card, producer),
            (move, _) => { producerCalls++; zones.MoveCardTo(child, ZoneType.Exile); return move; })
        {
            ExistingMoveContributionClaim = (_, card) => ReferenceEquals(card, child),
        });
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => ReferenceEquals(move.Card, retry),
            (move, _) => ++attempts == 1 ? throw new EntryBoardChanged() : move));
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => ReferenceEquals(move.Card, child),
            (move, _) => { ManifestEffect.Resolve(game.Alice, zones); return move; }));

        var context = Majik.Core.Abilities.ResolutionContext.For(game.Bob, null, game.Context(), null);
        var failure = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await zones.MoveCardsToAsync([new(producer, ZoneType.Graveyard), new(retry, ZoneType.Graveyard)], context));

        Assert.Contains("Mountain contributed an undeclared move of Forest", failure.Message);
        Assert.Equal(1, producerCalls);
        Assert.Equal(2, attempts);
        Assert.Equal(original, forest.Ref);
        Assert.Empty(moves);
        await zones.MoveCardToAsync(forest, ZoneType.Exile, context);
        Assert.Same(forest, Assert.Single(moves).Card);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task EntryPaymentsBelongToTheProposalEvenWhenBothProposeTheSameEntrant(bool bobActive, bool rejectEarlier)
    {
        using var game = new TestGame(carol: new());
        var zones = game.Services.Zones;
        game.SetTurn(bobActive ? game.Bob : game.Carol);
        var entrant = game.Place(game.Alice, "Forest", ZoneType.Library);
        var earlier = game.Place(game.Carol, "Swamp", ZoneType.Hand);
        var later = game.Place(game.Bob, "Mountain", ZoneType.Hand);
        var original = entrant.Ref;
        var life = game.Alice.LifeTotal;
        var moves = game.Record<CardMovedEvent>();
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => ReferenceEquals(move.Card, earlier) || ReferenceEquals(move.Card, later),
            (move, _) => move,
            async (move, _, ctx) =>
            {
                await zones.MoveCardToAsync(entrant, ZoneType.Battlefield, ctx, game.Alice,
                    entersTapped: ReferenceEquals(move.Card, earlier));
                return move;
            }));
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => ReferenceEquals(move.Card, entrant), (move, _) => move,
            (move, _, ctx) =>
            {
                Assert.True(ctx.EntryBatch!.CanPayLife(game.Alice, life));
                ctx.EntryBatch.ReserveLife(game.Alice, move.EntersTapped ? 3 : 2);
                return ValueTask.FromResult<ZoneMoveIntent?>(move.EntersTapped && rejectEarlier ? null : move);
            }));

        await zones.MoveCardsToAsync([new ZoneMove(earlier, ZoneType.Graveyard), new ZoneMove(later, ZoneType.Graveyard)],
            new Majik.Core.Abilities.ResolutionContext(game.Alice, null, game.Context(game.Alice), []));

        Assert.Equal(life - (rejectEarlier ? 2 : 3), game.Alice.LifeTotal);
        Assert.Equal(original.Incarnation + 1, entrant.Ref.Incarnation);
        Assert.Equal(!rejectEarlier, Assert.IsAssignableFrom<Permanent>(entrant).IsTapped);
        ICard[] expected = rejectEarlier ? [earlier, later, entrant] : [earlier, entrant, later];
        Assert.Equal(expected, moves.Select(move => move.Card));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AContributedMoveKeepsItsReplacementChoicePolicy(bool synchronous)
    {
        using var game = new TestGame();
        var zones = game.Services.Zones;
        var mox = game.Place(game.Alice, Majik.Core.CardData.Factories.MoxDiamondFactory.Create(
            game.Alice, game.Services.Replacements, agentSelector: null), ZoneType.Hand);
        var land = game.Place(game.Alice, "Forest", ZoneType.Hand);
        var side = game.Place(game.Bob, "Mountain", ZoneType.Hand);
        var choices = game.Script(game.Alice);
        choices.QueueYesNo(true);
        choices.QueueFromHand(land);
        var moves = game.Record<CardMovedEvent>();
        var discards = game.Record<DiscardedEvent>();
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => ReferenceEquals(move.Card, side), (move, _) => move,
            async (move, _, ctx) =>
            {
                if (synchronous) zones.MoveCardTo(mox, ZoneType.Battlefield, game.Alice);
                else await zones.MoveCardToAsync(mox, ZoneType.Battlefield, ctx, game.Alice);
                return move;
            }));

        await zones.MoveCardsToAsync([new ZoneMove(side, ZoneType.Exile)],
            new Majik.Core.Abilities.ResolutionContext(game.Alice, null, game.Context(game.Alice), []));

        Assert.Equal(synchronous ? ZoneType.Graveyard : ZoneType.Battlefield, mox.Zone);
        Assert.Equal(synchronous ? ZoneType.Hand : ZoneType.Graveyard, land.Zone);
        ICard[] expected = synchronous ? [side, mox] : [side, mox, land];
        Assert.Equal(expected, moves.Select(move => move.Card));
        if (synchronous) Assert.Empty(discards);
        else Assert.Same(land, Assert.Single(discards).Card);
    }

    [Fact]
    public async Task RepeatedOrdinaryContributionsKeepTheNestedReplacementLimit()
    {
        using var game = new TestGame();
        var zones = game.Services.Zones;
        var forest = game.Place(game.Alice, "Forest", ZoneType.Library);
        var original = forest.Ref;
        var moves = game.Record<CardMovedEvent>();
        var repeats = true;
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => repeats && ReferenceEquals(move.Card, forest),
            (_, _) => { zones.MoveCardTo(forest, ZoneType.Graveyard); return null; }));
        var ctx = new Majik.Core.Abilities.ResolutionContext(game.Alice, null, game.Context(game.Alice), []);

        var failure = await Assert.ThrowsAsync<ReplacementLoopException>(async () =>
            await zones.MoveCardToAsync(forest, ZoneType.Graveyard, ctx));

        Assert.Contains("nested move contributions", failure.Message);
        Assert.Equal(original, forest.Ref);
        Assert.Empty(moves);
        repeats = false;
        zones.MoveCardTo(forest, ZoneType.Hand);
        Assert.Same(forest, Assert.Single(game.Alice.Zones.Hand.CardsView));
    }

    [Fact]
    public async Task AProtectedBatchPlacesTheNewManifestBeforeNotifyingEitherObjectOfAStandInDeparture()
    {
        using var game = new TestGame();
        var zones = game.Services.Zones;
        var forest = game.Place(game.Alice, "Forest", ZoneType.Library);
        var previous = Assert.IsAssignableFrom<Permanent>(ManifestEffect.Resolve(game.Alice, zones));
        var island = game.Place(game.Alice, "Island", ZoneType.Library);
        var side = game.Place(game.Bob, "Mountain", ZoneType.Hand);
        var notices = new List<ICard>();
        var moves = game.Record<CardMovedEvent>();
        Permanent? entered = null;
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => ReferenceEquals(move.Card, side),
            (move, _) => { entered = ManifestEffect.Resolve(game.Alice, zones); return move; }));
        void Record(Card card)
        {
            card.ZoneChanged += (_, _) =>
            {
                Assert.Empty(game.Alice.Zones.Library.CardsView);
                Assert.Same(entered, Assert.Single(game.Alice.Zones.Battlefield.CardsView));
                Assert.Same(forest, Assert.Single(game.Alice.Zones.Graveyard.CardsView));
                notices.Add(card);
            };
        }
        Record(previous);
        Record(forest);
        Record(side);
        Record(island);

        await zones.MoveCardsToAsync([new ZoneMove(previous, ZoneType.Graveyard), new ZoneMove(side, ZoneType.Exile)],
            new Majik.Core.Abilities.ResolutionContext(game.Alice, null, game.Context(game.Alice), []));

        Assert.Equal(new ICard[] { previous, forest, side, island }, notices);
        Assert.Equal(new ICard?[] { previous, side, entered }, moves.Select(move => move.Card));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task OnlyTheWinningProposalPaysItsPreparedEntryCost(bool bobActive, bool cancelManifest)
    {
        using var game = new TestGame();
        var zones = game.Services.Zones;
        game.SetTurn(bobActive ? game.Bob : game.Alice);
        var land = game.Place(game.Alice, "Breeding Pool", ZoneType.Library);
        var island = game.Place(game.Alice, "Island", ZoneType.Library);
        var side = game.Place(game.Bob, "Mountain", ZoneType.Hand);
        var oldLife = game.Alice.LifeTotal;
        var initial = land.Ref;
        var moves = game.Record<CardMovedEvent>();
        Permanent? wrapper = null;
        game.Script(game.Alice).QueueYesNo(true);
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => ReferenceEquals(move.Card, side),
            (move, _) => { wrapper = ManifestEffect.Resolve(game.Alice, zones); return move; }));
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => move.Card is ManifestedCreature,
            (move, _) => move,
            (move, _, ctx) =>
            {
                Assert.True(ctx.EntryBatch!.CanPayLife(game.Alice, oldLife));
                return ValueTask.FromResult<ZoneMoveIntent?>(cancelManifest ? null : move);
            }));

        await zones.MoveCardsToAsync([new ZoneMove(side, ZoneType.Exile), new ZoneMove(land, ZoneType.Battlefield)],
            new Majik.Core.Abilities.ResolutionContext(game.Alice, null, game.Context(game.Alice), []),
            prepared: () => Assert.Empty(Fx.DrawCardsForTests(game.Alice, 1)));

        Assert.Equal(oldLife - (cancelManifest ? 2 : 0), game.Alice.LifeTotal);
        Assert.Equal(initial.Incarnation + 1, land.Ref.Incarnation);
        Assert.Same(island, Assert.Single(game.Alice.Zones.Library.CardsView));
        var entry = Assert.Single(moves, move => move.ToZone == ZoneType.Battlefield);
        Assert.Same(cancelManifest ? land : wrapper, entry.Card);
        Assert.Same(entry.Card, Assert.Single(game.Alice.Zones.Battlefield.CardsView));
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, false, true)]
    [InlineData(false, true, false)]
    [InlineData(false, true, true)]
    [InlineData(true, false, false)]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    [InlineData(true, true, true)]
    public async Task ARejectedPredecessorLeavesTheExactAwaitedManifestAvailable(bool bobActive, bool priest, bool redirect)
    {
        using var game = new TestGame();
        var zones = game.Services.Zones;
        game.SetTurn(bobActive ? game.Bob : game.Alice);
        var forest = game.Place(game.Alice, "Forest", ZoneType.Library);
        var side = game.Place(game.Bob, "Mountain", ZoneType.Hand);
        if (priest) game.Place(game.Bob, "Containment Priest");
        var original = forest.Ref;
        var moves = game.Record<CardMovedEvent>();
        Permanent? wrapper = null;
        var offered = 0;
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => ReferenceEquals(move.Card, side),
            (move, _) =>
            {
                wrapper = ManifestEffect.Resolve(game.Alice, zones);
                return move;
            }));
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => ReferenceEquals(move.Card, forest) && move.ToZone == ZoneType.Graveyard,
            (move, _) => redirect ? move with { ToZone = ZoneType.Library } : null));
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => move.Card is ManifestedCreature && move.ToZone == ZoneType.Battlefield,
            (move, _) => { offered++; return move; }, oneShot: true));

        await zones.MoveCardsToAsync([new ZoneMove(forest, ZoneType.Graveyard), new ZoneMove(side, ZoneType.Exile)],
            new Majik.Core.Abilities.ResolutionContext(game.Bob, null, game.Context(game.Bob), []));

        Assert.Equal(1, offered);
        Assert.NotNull(wrapper);
        var departure = Assert.Single(moves, move => ReferenceEquals(move.Card, forest) || ReferenceEquals(move.Card, wrapper));
        Assert.Same(priest ? forest : wrapper, departure.Card);
        Assert.Equal(priest ? ZoneType.Exile : ZoneType.Battlefield, departure.ToZone);
        Assert.Equal(original.Incarnation + 1, forest.Ref.Incarnation);
        Assert.Empty(game.Alice.Zones.Library.GetCards());
    }

    [Fact]
    public async Task RejectedOwnersReleaseSuccessiveAwaitedProposalsInInstructionOrder()
    {
        using var game = new TestGame();
        var zones = game.Services.Zones;
        game.SetTurn(game.Bob);
        var forest = game.Place(game.Alice, "Forest", ZoneType.Library);
        var side = game.Place(game.Bob, "Mountain", ZoneType.Hand);
        var moves = game.Record<CardMovedEvent>();
        var ctx = new Majik.Core.Abilities.ResolutionContext(game.Bob, null, game.Context(game.Bob), []);
        Permanent? first = null, successor = null;
        var offers = new List<ICard>();
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => ReferenceEquals(move.Card, side),
            (move, _) =>
            {
                first = ManifestEffect.Resolve(game.Alice, zones);
                successor = ManifestEffect.Resolve(game.Alice, zones);
                return move;
            }));
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => ReferenceEquals(move.Card, forest),
            (move, _) =>
            {
                offers.Add(move.Card);
                Assert.False(game.Alice.Zones.Library.RemoveCard(forest));
                return null;
            }));
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => move.Card is ManifestedCreature,
            (move, _) =>
            {
                offers.Add(move.Card);
                Assert.False(game.Alice.Zones.Library.RemoveCard(forest));
                return ReferenceEquals(move.Card, first) ? null : move;
            }));

        await zones.MoveCardsToAsync([new ZoneMove(forest, ZoneType.Graveyard), new ZoneMove(side, ZoneType.Exile)], ctx);

        Assert.NotNull(successor);
        Assert.Equal(new ICard?[] { forest, first, successor }, offers);
        Assert.Same(successor, Assert.Single(game.Alice.Zones.Battlefield.CardsView));
        Assert.Empty(game.Alice.Zones.Library.CardsView);
        Assert.Single(moves, m => m.FromZone == ZoneType.Library && ReferenceEquals(m.Card, successor));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AReservedLibraryCardCannotBePlacedByDirectWritesOrHarvested(bool priest)
    {
        using var game = new TestGame();
        var zones = game.Services.Zones;
        var forest = game.Place(game.Alice, "Forest", ZoneType.Library);
        var island = game.Place(game.Alice, "Island", ZoneType.Library);
        if (priest) game.Place(game.Bob, "Containment Priest");
        var original = forest.Ref;
        var moves = game.Record<CardMovedEvent>();
        var attempted = false;
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => move.Card is ManifestedCreature,
            (move, _) =>
            {
                attempted = true;
                Assert.False(game.Alice.Zones.Library.RemoveCard(forest));
                game.Alice.Zones.Hand.AddCard(forest);
                game.Alice.Zones.Hand.InsertCardAt(0, forest);
                forest.ChangeZone(ZoneType.Hand, null);
                var ctx = new Majik.Core.Abilities.ResolutionContext(game.Alice, null, game.Context(game.Alice), []);
                var harvest = LibraryRevealUntil.ResolveAsync(game.Alice, ctx, "reveal until land", RevealMatch.Land,
                    RevealHitDestination.Hand, RevealRemainderDestination.RandomBottom);
                Assert.True(harvest.IsCompletedSuccessfully);
                Assert.Same(forest, harvest.Result.Found);
                Assert.Null(harvest.Result.Move);
                Assert.Empty(game.Alice.Zones.Hand.CardsView);
                Assert.Equal(new ICard[] { forest, island }, game.Alice.Zones.Library.CardsView);
                Assert.Equal(original, forest.Ref);
                return move;
            }, oneShot: true));

        var wrapper = ManifestEffect.Resolve(game.Alice, zones);

        Assert.True(attempted);
        Assert.Same(island, Assert.Single(game.Alice.Zones.Library.CardsView));
        Assert.Same(priest ? forest : wrapper, Assert.Single(moves).Card);
        Assert.Equal(original.Incarnation + 1, forest.Ref.Incarnation);
    }

    [Fact]
    public async Task AFailedPreparedCallbackReleasesTheReservedSourceBeforeTheNextDraw()
    {
        using var game = new TestGame();
        var zones = game.Services.Zones;
        var forest = game.Place(game.Alice, "Forest", ZoneType.Library);
        var side = game.Place(game.Bob, "Mountain", ZoneType.Hand);
        var ctx = new Majik.Core.Abilities.ResolutionContext(game.Alice, null, game.Context(game.Alice), []);
        var moves = game.Record<CardMovedEvent>();
        var draws = game.Record<CardDrawnEvent>();
        var original = forest.Ref;
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => ReferenceEquals(move.Card, side),
            (_, _) => { ManifestEffect.Resolve(game.Alice, zones); return null; }, oneShot: true));

        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await zones.MoveCardsToAsync([new ZoneMove(side, ZoneType.Graveyard)], ctx,
                prepared: () => throw new InvalidOperationException()));

        Assert.Empty(moves);
        Assert.Equal(original, forest.Ref);
        var drawn = await Fx.DrawCardsAsync(game.Alice, 1, ctx);
        Assert.Same(forest, Assert.Single(drawn));
        Assert.Same(forest, Assert.Single(draws).Card);
        Assert.Equal(original.Incarnation + 1, forest.Ref.Incarnation);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task APreparedCallbackCannotCommitTheStaleIncarnationOfAnOrdinaryMove(bool synchronousContribution)
    {
        using var game = new TestGame();
        var zones = game.Services.Zones;
        var forest = game.Place(game.Alice, "Forest", ZoneType.Library);
        var side = game.Place(game.Bob, "Mountain", ZoneType.Hand);
        var original = forest.Ref;
        var moves = game.Record<CardMovedEvent>();
        if (synchronousContribution)
        {
            game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
                (move, _) => ReferenceEquals(move.Card, side),
                (move, _) => { zones.MoveCardTo(forest, ZoneType.Graveyard); return move; }));
        }

        await zones.MoveCardsToAsync(
            synchronousContribution ? [new ZoneMove(side, ZoneType.Exile)] : [new ZoneMove(forest, ZoneType.Graveyard)],
            new Majik.Core.Abilities.ResolutionContext(game.Alice, null, game.Context(game.Alice), []),
            prepared: () =>
            {
                Fx.MoveToExile(forest);
                zones.MoveCardTo(forest, ZoneType.Library);
            });

        Assert.Equal(ZoneType.Library, forest.Zone);
        Assert.Equal(original.Incarnation + 2, forest.Ref.Incarnation);
        Assert.Equal(new[] { ZoneType.Exile, ZoneType.Library },
            moves.Where(move => ReferenceEquals(move.Card, forest)).Select(move => move.ToZone));
    }

    [Fact]
    public void AMoveMadeAlone_IsABatchOfOne_WithNoBatchEvent()
    {
        var bear = Bears(1)[0];
        var moved = _game.Record<CardMovedEvent>();
        var together = _game.Record<CardsMovedTogetherEvent>();

        _game.Services.Zones.MoveCardTo(bear, ZoneType.Graveyard);

        moved.Should().ContainSingle().Which.Simultaneous.Should().BeNull();
        together.Should().BeEmpty();
    }

    /// <summary>The effects that end with a permanent leaving are looked for
    /// once per event, not once per card that left (performance: a sweeper of
    /// N creatures prunes once).</summary>
    [Fact]
    public void ASweepOfManyCreatures_PrunesTheEndedEffectsOnce()
    {
        var bears = Bears(20);
        var before = _game.Services.Effects.PruneCount;

        _game.Services.Zones.MoveCardsTo(bears.Select(b => new ZoneMove(b, ZoneType.Graveyard)).ToList());

        (_game.Services.Effects.PruneCount - before).Should().Be(1);
    }

    /// <summary>One by one, each departure prunes.</summary>
    [Fact]
    public void CreaturesMovedOneByOne_PruneOnceEach()
    {
        var bears = Bears(3);
        var before = _game.Services.Effects.PruneCount;

        foreach (var bear in bears) _game.Services.Zones.MoveCardTo(bear, ZoneType.Graveyard);

        (_game.Services.Effects.PruneCount - before).Should().Be(3);
    }
}
