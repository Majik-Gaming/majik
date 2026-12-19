using FluentAssertions;
using Majik.Core.Cards;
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
            var wrapper = _game.Alice.Zones.Battlefield.GetCards().OfType<ManifestedCreature>().Should().ContainSingle().Which;
            wrapper.UnderlyingCard.Should().BeSameAs(top);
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
        ManifestedCreature? wrapper;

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
        ManifestedCreature? wrapper = null;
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
        Assert.Equal(priest ? 0 : 1, game.Alice.Zones.Battlefield.GetCards().OfType<ManifestedCreature>().Count());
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
        ManifestedCreature? wrapper = null;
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
        ManifestedCreature? wrapper = null;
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
        ManifestedCreature? wrapper = null;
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
