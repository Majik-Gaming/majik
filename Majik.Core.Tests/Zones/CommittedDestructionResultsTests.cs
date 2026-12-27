using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Primitives;
using Majik.Core.Services;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Zones;

[Trait("Category", "Guard")]
public sealed class CommittedDestructionResultsTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task AReplacementContributionIsExcludedEvenWhenItMovesTheSameCard(bool bobActive, bool sameCard)
    {
        using var game = new TestGame();
        game.SetTurn(bobActive ? game.Bob : game.Alice);
        var zones = game.Services.Zones;
        var cancelled = game.Place(game.Bob, "Serra Angel");
        var contributed = sameCard ? cancelled : game.Place(game.Bob, "Cloud Sprite");
        var destroyed = game.Place(game.Alice, "Grizzly Bears");
        var expected = destroyed.Ref;
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => move.Card == cancelled && move.ToZone == ZoneType.Graveyard, (_, _) => null,
            async (_, _, context) =>
            {
                await zones.MoveCardToAsync(contributed, ZoneType.Exile, context);
                return null;
            })
        {
            ExistingMoveContributionClaim = (_, card) => card == contributed,
        });
        var moves = game.Record<CardMovedEvent>();

        var result = await Fx.DestroyAndReportAsync([cancelled, destroyed], Context(game));

        Assert.Equal(new CommittedZoneMove(expected, ZoneType.Battlefield, ZoneType.Graveyard, destroyed.Ref, game.Alice, WasCreature: true),
            Assert.Single(result));
        Assert.Equal(ZoneType.Exile, contributed.Zone);
        Assert.Equal(sameCard ? ZoneType.Exile : ZoneType.Battlefield, cancelled.Zone);
        Assert.Equal(ZoneType.Graveyard, destroyed.Zone);
        var batch = Assert.Single(moves, move => move.Card == contributed).Simultaneous;
        Assert.NotNull(batch);
        Assert.Same(batch, Assert.Single(moves, move => move.Card == destroyed).Simultaneous);
    }

    [Fact]
    public async Task DuplicatingADestroyedObjectCannotSpendItsShieldThenDestroyIt()
    {
        using var game = new TestGame();
        var shielded = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        shielded.AddRegenerationShield();
        var normal = game.Place(game.Bob, "Serra Angel");
        var original = normal.Ref;

        var result = await Fx.DestroyAndReportAsync([shielded, normal, shielded, normal], Context(game));

        Assert.Equal(new CommittedZoneMove(original, ZoneType.Battlefield, ZoneType.Graveyard, normal.Ref, game.Bob, WasCreature: true),
            Assert.Single(result));
        Assert.Equal(ZoneType.Battlefield, shielded.Zone);
        Assert.Equal(0, shielded.RegenerationShieldCount);
        Assert.True(shielded.IsTapped);
    }

    [Fact]
    public async Task AStaleOriginalProposalCannotMoveTheReturnedObject()
    {
        using var game = new TestGame();
        var flyer = game.Place(game.Bob, "Serra Angel");
        var old = flyer.Ref;
        game.Leave(flyer, ZoneType.Exile);
        game.Enter(game.Bob, flyer);
        var current = flyer.Ref;
        Assert.NotEqual(old, current);

        var moves = game.Record<CardMovedEvent>();
        var results = await game.Services.Zones.MoveCardsReportingAsync(
            [new ZoneMove(flyer, ZoneType.Graveyard) { ExpectedObject = old }], Context(game));

        Assert.Empty(results);
        Assert.Empty(moves);
        Assert.Equal(current, flyer.Ref);
        Assert.Equal(ZoneType.Battlefield, flyer.Zone);
    }

    private static ResolutionContext Context(TestGame game) => new(game.Alice, game.Script(game.Alice), game.Context(), []);
}
